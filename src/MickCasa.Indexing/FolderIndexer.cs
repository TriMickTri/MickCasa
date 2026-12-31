using System.Diagnostics;
using System.IO;
using MickCasa.Catalog;

namespace MickCasa.Indexing;

public sealed record ScanUpdate(
    IReadOnlyList<string> Folders, IReadOnlyList<Photo> Photos, IReadOnlyList<string> Warnings,
    int Examined, int Reused, int Failed);

public sealed record ScanResult(bool Complete, int Examined, int Reused, int Failed, int Removed, int RemovedFolders);

public sealed class FolderIndexer(PhotoCatalog catalog, PhotoImaging imaging)
{
    private static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;

    // The caller awaits each delivery, providing backpressure even when the UI is busy.
    public async Task<ScanResult> ScanAsync(string root, Func<ScanUpdate, Task> publish, CancellationToken token)
    {
        using var traceScanAsync = global::MickCasa.Catalog.CodeTrace.Enter("ScanAsync");
        try
        {
            string scanId = Guid.NewGuid().ToString("N");
            List<string> events = [ScanLog.Entry("SCAN_STARTED", root)];
            try
            {
                var result = await ScanCoreAsync(root, publish, token, scanId, events).ConfigureAwait(false);
                if (!result.Complete) traceScanAsync?.Incomplete();
                events.Add(ScanLog.Entry(result.Complete ? "SCAN_COMPLETE" : "SCAN_INCOMPLETE", root));
                return result;
            }
            catch (OperationCanceledException)
            {
                events.Add(ScanLog.Entry("SCAN_CANCELED", root));
                throw;
            }
            catch
            {
                events.Add(ScanLog.Entry("SCAN_FAILED", root));
                throw;
            }
            finally { ScanLog.Write(catalog.DataDirectory, scanId, events); }
        }
        catch (Exception traceError)
        {
            traceScanAsync?.Fail(traceError);
            throw;
        }
    }

    private async Task<ScanResult> ScanCoreAsync(string root, Func<ScanUpdate, Task> publish, CancellationToken token,
        string scanId, List<string> events)
    {
        using var traceScanCoreAsync = global::MickCasa.Catalog.CodeTrace.Enter("ScanCoreAsync");
        try
        {
            var snapshot = catalog.Read(root);
            var oldPhotos = snapshot.Photos.ToDictionary(photo => photo.Path, PathComparer);
            var missingFolders = new HashSet<string>(snapshot.Folders, PathComparer);
            var seenFolders = new HashSet<string>(PathComparer);
            var missingPhotos = new HashSet<string>(oldPhotos.Keys, PathComparer);
            var pending = new Stack<DirectoryInfo>();
            pending.Push(new DirectoryInfo(root));

            List<string> folders = [];
            List<Photo> photos = [];
            Dictionary<string, byte[]> thumbnails = [];
            List<string> warnings = [];
            int examined = 0, reused = 0, failed = 0, visits = 0, removed = 0;
            bool complete = true;
            var sinceBatch = Stopwatch.StartNew();

            async Task Flush()
            {
                using var traceFlush = global::MickCasa.Catalog.CodeTrace.Enter("Flush");
                try
                {
                    token.ThrowIfCancellationRequested();
                    if (folders.Count > 0 || photos.Count > 0)
                    {
                        catalog.Store(root, folders, photos, thumbnails);
                        foreach (var photo in photos)
                        {
                            events.Add(ScanLog.Entry(photo.Error is null ? "IMAGE_INDEXED" : "IMAGE_FAILED", photo.Path));
                            if (oldPhotos.TryGetValue(photo.Path, out var previous) && !previous.ThumbnailStored)
                                imaging.DiscardLegacyThumbnail(previous.Thumbnail);
                        }
                    }
                    ScanLog.Write(catalog.DataDirectory, scanId, events);
                    events.Clear();
                    var update = new ScanUpdate(folders, photos, warnings, examined, reused, failed);
                    folders = [];
                    photos = [];
                    thumbnails.Clear();
                    warnings = [];
                    visits = 0;
                    await publish(update).ConfigureAwait(false);
                    sinceBatch.Restart();
                }
                catch (Exception traceError)
                {
                    traceFlush?.Fail(traceError);
                    throw;
                }
            }

            while (pending.TryPop(out var directory))
            {
                await ScanDirectory(directory).ConfigureAwait(false);
            }

            if (!Directory.Exists(root))
            {
                complete = false;
                warnings.Add($"Root unavailable: {root}");
            }

            await Flush().ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (complete && (missingFolders.Count > 0 || missingPhotos.Count > 0))
            {
                var removedPhotos = missingPhotos.Select(path => oldPhotos[path]).ToArray();
                catalog.RemoveMissing(root, missingFolders.ToArray(), removedPhotos);
                foreach (string path in missingFolders)
                    events.Add(ScanLog.Entry("FOLDER_REMOVED", path));
                foreach (var photo in removedPhotos)
                {
                    events.Add(ScanLog.Entry("IMAGE_REMOVED", photo.Path));
                    if (!photo.ThumbnailStored) imaging.DiscardLegacyThumbnail(photo.Thumbnail);
                }
                removed = removedPhotos.Length;
            }
            if (!complete) traceScanCoreAsync?.Incomplete();
            return new ScanResult(complete, examined, reused, failed, removed, complete ? missingFolders.Count : 0);

            async Task ScanDirectory(DirectoryInfo directory)
            {
                using var traceScanDirectory = global::MickCasa.Catalog.CodeTrace.Enter("ScanDirectory");
                try
                {
                    token.ThrowIfCancellationRequested();
                    events.Add(ScanLog.Entry("FOLDER_SCANNED", directory.FullName));
                    IEnumerator<FileSystemInfo> enumerator;
                    try
                    {
                        enumerator = directory.EnumerateFileSystemInfos("*", new EnumerationOptions
                        {
                            AttributesToSkip = 0,
                            IgnoreInaccessible = false
                        }).GetEnumerator();
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    {
                        RecordDirectoryFailure(error);
                        if (warnings.Count >= 64 || sinceBatch.ElapsedMilliseconds >= 100)
                            await Flush().ConfigureAwait(false);
                        return;
                    }

                    using var entries = enumerator;
                    bool recorded = false;
                    while (MoveNext())
                    {
                        token.ThrowIfCancellationRequested();
                        if (entries.Current is DirectoryInfo child)
                        {
                            if ((child.Attributes & FileAttributes.ReparsePoint) == 0)
                            {
                                DiscoverFolder(child.FullName);
                                pending.Push(child);
                            }
                        }
                        else if (entries.Current is FileInfo file &&
                                 (IsPhoto(file.Extension) || Photo.IsVideoExtension(file.Extension)))
                        {
                            examined++;
                            missingPhotos.Remove(file.FullName);
                            oldPhotos.TryGetValue(file.FullName, out var old);
                            var photo = Inspect(file, directory.FullName, old, thumbnails);
                            if (ReferenceEquals(photo, old) || old?.Thumbnail is not null && old.Thumbnail == photo.Thumbnail)
                                reused++;
                            if (!ReferenceEquals(photo, old)) photos.Add(photo);
                            else events.Add(ScanLog.Entry("IMAGE_REUSED", photo.Path));
                            if (photo.Error is not null)
                            {
                                failed++;
                                warnings.Add($"{photo.Path}: {photo.Error}");
                            }
                        }
                        if (++visits >= 64 || sinceBatch.ElapsedMilliseconds >= 100 || examined == 1 && photos.Count == 1)
                            await Flush().ConfigureAwait(false);
                    }
                    if (++visits >= 64 || sinceBatch.ElapsedMilliseconds >= 100)
                        await Flush().ConfigureAwait(false);

                    bool MoveNext()
                    {
                        using var traceMoveNext = global::MickCasa.Catalog.CodeTrace.Enter("MoveNext");
                        try
                        {
                            try
                            {
                                bool more = entries.MoveNext();
                                if (!recorded)
                                {
                                    DiscoverFolder(directory.FullName);
                                    recorded = true;
                                }
                                return more;
                            }
                            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                            {
                                RecordDirectoryFailure(error);
                                return false;
                            }
                        }
                        catch (Exception traceError)
                        {
                            traceMoveNext?.Fail(traceError);
                            throw;
                        }
                    }

                    void RecordDirectoryFailure(Exception error)
                    {
                        using var traceRecordDirectoryFailure = global::MickCasa.Catalog.CodeTrace.Enter("RecordDirectoryFailure");
                        try
                        {
                            complete = false;
                            events.Add(ScanLog.Entry("FOLDER_FAILED", directory.FullName));
                            warnings.Add($"{directory.FullName}: {error.Message}");
                        }
                        catch (Exception traceError)
                        {
                            traceRecordDirectoryFailure?.Fail(traceError);
                            throw;
                        }
                    }
                }
                catch (Exception traceError)
                {
                    traceScanDirectory?.Fail(traceError);
                    throw;
                }
            }

            void DiscoverFolder(string path)
            {
                using var traceDiscoverFolder = global::MickCasa.Catalog.CodeTrace.Enter("DiscoverFolder");
                try
                {
                    if (seenFolders.Add(path) && !missingFolders.Remove(path)) folders.Add(path);
                }
                catch (Exception traceError)
                {
                    traceDiscoverFolder?.Fail(traceError);
                    throw;
                }
            }
        }
        catch (Exception traceError)
        {
            traceScanCoreAsync?.Fail(traceError);
            throw;
        }
    }

    private Photo Inspect(FileInfo file, string folder, Photo? old, Dictionary<string, byte[]> thumbnails)
    {
        using var traceInspect = global::MickCasa.Catalog.CodeTrace.Enter("Inspect");
        try
        {
            long length = -1, modified = -1;
            try
            {
                length = file.Length;
                modified = file.LastWriteTimeUtc.Ticks;
                if (old?.Thumbnail is { } key && old.Length == length && old.Modified == modified)
                {
                    if (old.ThumbnailStored) return old;
                    try
                    {
                        thumbnails.Add(key, imaging.ReadLegacyThumbnail(key));
                        return old with { ThumbnailStored = true };
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    {
                        // Regenerate if the old cache file is unavailable.
                    }
                }

                bool isVideo = Photo.IsVideoExtension(file.Extension);
                byte[]? bytes = isVideo ? VideoThumbnail.Create(file.FullName) : PhotoImaging.CreateThumbnail(file.FullName);
                file.Refresh();
                if (file.Length != length || file.LastWriteTimeUtc.Ticks != modified)
                    throw new IOException("The file changed during indexing. Rescan to retry.");
                if (bytes is null)
                    return old is { Thumbnail: null, Error: null } && old.Length == length && old.Modified == modified
                        ? old : new Photo(file.FullName, folder, length, modified, null, null);
                string thumbnail = Guid.NewGuid().ToString("N");
                thumbnails.Add(thumbnail, bytes);
                return new Photo(file.FullName, folder, length, modified, thumbnail, null) { ThumbnailStored = true };
            }
            catch (Exception error) when (PhotoImaging.IsImageError(error))
            {
                return new Photo(file.FullName, folder, length, modified, null, error.Message);
            }
        }
        catch (Exception traceError)
        {
            traceInspect?.Fail(traceError);
            throw;
        }
    }

    private static bool IsPhoto(string extension)
    {
        using var traceIsPhoto = global::MickCasa.Catalog.CodeTrace.Enter("IsPhoto");
        try
        {
            return extension.ToLowerInvariant() is ".jpg" or ".jpeg" or ".png";
        }
        catch (Exception traceError)
        {
            traceIsPhoto?.Fail(traceError);
            throw;
        }
    }
}

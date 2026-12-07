using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Data.Sqlite;
using MickCasa.Catalog;
using MickCasa.Indexing;

if (args.Length is < 2 or > 3 || args[0] is not ("fixture" or "check" or "window" or "restore"))
    throw new ArgumentException("Usage: fixture|check <new-working-directory> [image-count], or window|restore <existing-fixture>");

string work = Path.GetFullPath(args[1]);
if (args[0] is "window" or "restore")
{
    WindowCheck.Run(work, args[0] == "restore");
    return;
}

if (Directory.Exists(work))
    throw new IOException("Use a new working directory for each verification run.");

int count = args.Length == 3 ? int.Parse(args[2]) : 10_000;
Require(count >= 4, "The fixture needs at least four images.");
string root = Path.Combine(work, "Photos");
string nested = Path.Combine(root, "Nested");
string data = Path.Combine(work, "Data");
string cache = Path.Combine(data, "thumbnails");
Directory.CreateDirectory(nested);

byte[][] samples = Enumerable.Range(0, 24).Select(i => EncodeImage(i)).ToArray();
for (int i = 0; i < count - 2; i++)
    File.WriteAllBytes(Path.Combine(root, $"Photo-{i:D5}.png"), samples[i % samples.Length]);

string portrait = Path.Combine(nested, "Oriented.jpg");
File.WriteAllBytes(portrait, EncodeImage(0, 6));
File.WriteAllText(Path.Combine(root, "Unreadable.png"), "deliberately invalid image");
Console.WriteLine($"Created {count:N0} photo candidates at {root}");

if (args[0] == "fixture") return;

var catalog = new PhotoCatalog(data);
var imaging = new PhotoImaging(cache);
string diagnostics = Path.Combine(data, "diagnostics");
string traceLog = Path.Combine(diagnostics, "code-trace.log");
string scanLog = Path.Combine(diagnostics, "scan.log");
string removedFolder = Directory.CreateDirectory(Path.Combine(root, "Empty folder")).FullName;
catalog.SaveSelection(root, nested);
var additionalRoot = Path.Combine(work, "Additional");
catalog.AddRoots([root, additionalRoot, root]);
var cold = await RunScan("Cold");
Require(cold is { Complete: true, Failed: 1, Reused: 0 } && cold.Examined == count, "Cold scan counts");
Require(File.Exists(scanLog) && !File.Exists(traceLog), "Scan logging is independent of the disabled code trace");
CodeTrace.SaveSetting(data, true);
Require(CodeTrace.ReadSetting(data), "Enabling code trace persists the setting");

catalog = new PhotoCatalog(data);
Require(catalog.ReadSelection() == (root, nested), "Selected subfolder persisted");
Require(catalog.ReadRoots().SequenceEqual(new[] { additionalRoot, root }), "Scan roots persisted without duplicates");
var snapshot = catalog.Read(root);
Require(snapshot.Photos.Count == count && snapshot.Folders.Count == 3, "Catalog restored");
var portraitRow = snapshot.Photos.Single(photo => photo.Path == portrait);
Require(portraitRow.ThumbnailStored, "Thumbnail stored in the database");
var cached = PhotoImaging.DecodeThumbnail(catalog.ReadThumbnail(portraitRow.Thumbnail!)!);
Require(cached.PixelWidth == 160 && cached.PixelHeight == 256, "Rotated cached dimensions");
Require(!Directory.Exists(cache), "Scanning does not create loose thumbnails");
var full = PhotoImaging.Decode(portrait, 2400);
Require(full.PixelWidth == 200 && full.PixelHeight == 320, "Rotated preview dimensions");
var rotated = new FormatConvertedBitmap(full, PixelFormats.Bgr24, null, 0);
var pixel = new byte[3];
rotated.CopyPixels(new System.Windows.Int32Rect(20, 20, 1, 1), pixel, 3, 0);
Require(pixel[2] > 200 && pixel[1] < 100 && pixel[0] < 100, "EXIF orientation 6 rotates clockwise");

string legacyKey = portraitRow.Thumbnail!;
Directory.CreateDirectory(cache);
string legacyFile = Path.Combine(cache, legacyKey);
File.WriteAllBytes(legacyFile, catalog.ReadThumbnail(legacyKey)!);
using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
       { DataSource = Path.Combine(data, "catalog.db") }.ToString()))
{
    connection.Open();
    using var command = connection.CreateCommand();
    command.CommandText = "DELETE FROM thumbnails WHERE key = $key";
    command.Parameters.AddWithValue("$key", legacyKey);
    command.ExecuteNonQuery();
}
Require(!catalog.Read(root).Photos.Single(photo => photo.Path == portrait).ThumbnailStored,
    "Legacy cache entry remains discoverable");
var unchanged = await RunScan("Unchanged");
Require(unchanged.Reused == count - 1 && unchanged.Failed == 1, "Existing thumbnails reused");
Require(catalog.ReadThumbnail(legacyKey) is not null && !File.Exists(legacyFile), "Legacy thumbnail imported into the database");

string changed = Path.Combine(root, "Photo-00000.png");
string removed = Path.Combine(root, "Photo-00001.png");
string added = Path.Combine(root, "Added.png");
string beforeKey = snapshot.Photos.Single(photo => photo.Path == changed).Thumbnail!;
string removedKey = snapshot.Photos.Single(photo => photo.Path == removed).Thumbnail!;
File.WriteAllBytes(changed, samples[8]);
File.SetLastWriteTimeUtc(changed, DateTime.UtcNow.AddMinutes(1));
File.Delete(removed);
Directory.Delete(removedFolder);
File.WriteAllBytes(added, samples[11]);
var reconciled = await RunScan("Reconcile");
Require(reconciled is { Complete: true, Removed: 1, RemovedFolders: 1, Failed: 1 } &&
    reconciled.Reused == count - 3, "Reconcile counts");
snapshot = catalog.Read(root);
Require(snapshot.Photos.Count == count && !snapshot.Photos.Any(photo => photo.Path == removed), "Removed row reconciled");
var after = snapshot.Photos.Single(photo => photo.Path == changed);
Require(after.Thumbnail != beforeKey && after.ThumbnailStored && catalog.ReadThumbnail(beforeKey) is null, "Changed preview replaced");
Require(catalog.ReadThumbnail(removedKey) is null, "Removed photo thumbnail deleted");
Require(snapshot.Photos.Any(photo => photo.Path == added && photo.Thumbnail is not null), "New photo indexed");

using (var cancellation = new CancellationTokenSource())
{
    File.Delete(added);
    try
    {
        await new FolderIndexer(catalog, imaging).ScanAsync(root, _ =>
        {
            cancellation.Cancel();
            return Task.CompletedTask;
        }, cancellation.Token);
        throw new InvalidOperationException("Expected scan cancellation");
    }
    catch (OperationCanceledException) { }
    Require(catalog.Read(root).Photos.Any(photo => photo.Path == added), "Partial scan did not reconcile deletions");
}

Directory.Move(root, Path.Combine(work, "Offline"));
var offline = await RunScan("Offline");
Require(!offline.Complete && catalog.Read(root).Photos.Count == count, "Offline root retained");
Require(PhotoImaging.DecodeThumbnail(catalog.ReadThumbnail(after.Thumbnail!)!).PixelWidth == 256, "Cached preview opens offline");
catalog.UpdateRoots([], [root]);
catalog = new PhotoCatalog(data);
Require(catalog.ReadRoots().SequenceEqual(new[] { additionalRoot }), "Removed roots stay untracked after reopening");
Require(catalog.Read(root).Photos.Count == count && catalog.ReadThumbnail(after.Thumbnail!) is not null,
    "Untracking preserves cached photos and thumbnails");
CodeTrace.SaveSetting(data, false);
var trace = File.ReadAllLines(traceLog);
Require(trace.Any(line => line.Contains("FolderIndexer.ScanAsync ENTER")) &&
    trace.Any(line => line.Contains("FolderIndexer.ScanAsync EXIT rc=0")) &&
    trace.Any(line => line.Contains("FolderIndexer.ScanAsync EXIT rc=1")) &&
    trace.Any(line => line.Contains("FolderIndexer.ScanAsync EXIT rc=2")) &&
    trace.Any(line => line.Contains("PhotoImaging.Decode EXIT rc=-1")), "Code trace records entries and outcome codes");
var calls = trace.GroupBy(line => line.Split(' ', 3)[1]);
Require(calls.All(call => call.Count() == 2), "Each traced call has a matched entry and exit");
Require(trace.Any(line => line.Split(' ')[2] == "FolderIndexer.ScanAsync") &&
    trace.Any(line => line.Contains(" ...FolderIndexer.ScanCoreAsync ENTER")) &&
    trace.Any(line => line.Contains(" ...FolderIndexer.ScanCoreAsync EXIT")) &&
    trace.Any(line => line.Contains(" ......FolderIndexer.ScanDirectory ENTER")),
    "Code trace indents nested calls and matching exits by three dots per level");
_ = catalog.ReadRoots();
Require(!CodeTrace.ReadSetting(data) && File.ReadAllLines(traceLog).Length == trace.Length, "Turning code trace off stops new entries");
var scanEvents = File.ReadAllText(scanLog);
Require(scanEvents.Contains(ScanLog.Entry("FOLDER_SCANNED", root)) &&
    scanEvents.Contains(ScanLog.Entry("IMAGE_INDEXED", changed)) &&
    scanEvents.Contains(ScanLog.Entry("IMAGE_REUSED", changed)) &&
    scanEvents.Contains(ScanLog.Entry("IMAGE_REMOVED", removed)) &&
    scanEvents.Contains(ScanLog.Entry("FOLDER_REMOVED", removedFolder)) &&
    scanEvents.Contains(ScanLog.Entry("ROOT_UNTRACKED", root)), "Scan log includes indexing and removal of folders and images");
Console.WriteLine("All verification checks passed.");

string originalBundle = Directory.CreateDirectory(Path.Combine(work, "Portable A")).FullName;
string originalPhotos = Directory.CreateDirectory(Path.Combine(originalBundle, "Family Photos")).FullName;
string originalFile = Path.Combine(originalPhotos, "Family.png");
File.WriteAllBytes(originalFile, samples[0]);
string portableData = Path.Combine(originalBundle, "MickCasa", "Data");
var portableCatalog = new PhotoCatalog(portableData);
Require(portableCatalog.PreparePortable(originalBundle, originalPhotos), "Portable catalog seeds the family photos root");
var portableIndexer = new FolderIndexer(portableCatalog, new PhotoImaging(Path.Combine(portableData, "thumbnails")));
await portableIndexer.ScanAsync(originalPhotos, _ => Task.CompletedTask, CancellationToken.None);
portableCatalog.SaveSelection(originalPhotos, originalPhotos);
string portableKey = portableCatalog.Read(originalPhotos).Photos.Single().Thumbnail!;
SqliteConnection.ClearAllPools();

string movedBundle = Path.Combine(work, "Portable B");
Directory.Move(originalBundle, movedBundle);
string movedPhotos = Path.Combine(movedBundle, "Family Photos");
portableData = Path.Combine(movedBundle, "MickCasa", "Data");
portableCatalog = new PhotoCatalog(portableData);
Require(!portableCatalog.PreparePortable(movedBundle, movedPhotos), "Moving the bundle does not require preparing a fresh catalog");
Require(portableCatalog.ReadRoots().SequenceEqual([movedPhotos]) &&
    portableCatalog.ReadSelection() == (movedPhotos, movedPhotos), "Moved roots and selection point to the new directory");
var movedPhoto = portableCatalog.Read(movedPhotos).Photos.Single();
Require(movedPhoto.Path == Path.Combine(movedPhotos, "Family.png") && File.Exists(movedPhoto.Path) &&
    movedPhoto.Thumbnail == portableKey && portableCatalog.ReadThumbnail(portableKey) is not null,
    "The moved catalog keeps its thumbnails and points to the original image in its new location");
portableIndexer = new FolderIndexer(portableCatalog, new PhotoImaging(Path.Combine(portableData, "thumbnails")));
var movedScan = await portableIndexer.ScanAsync(movedPhotos, _ => Task.CompletedTask, CancellationToken.None);
Require(movedScan is { Complete: true, Examined: 1, Reused: 1 }, "A scan after relocation reuses the prepared thumbnail");
Console.WriteLine("Portable catalog relocation passed.");

async Task<ScanResult> RunScan(string label)
{
    var elapsed = Stopwatch.StartNew();
    double? first = null;
    var result = await new FolderIndexer(catalog, imaging).ScanAsync(root, update =>
    {
        if (first is null && update.Photos.Any(photo => photo.Thumbnail is not null))
            first = elapsed.Elapsed.TotalMilliseconds;
        return Task.CompletedTask;
    }, CancellationToken.None);
    Console.WriteLine($"{label}: {elapsed.Elapsed.TotalSeconds:F2}s, first new thumbnail batch {first?.ToString("F0") ?? "n/a"} ms, {result}");
    return result;
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static byte[] EncodeImage(int variant, ushort? orientation = null)
{
    const int width = 320, height = 200, stride = width * 3;
    var bytes = new byte[height * stride];
    for (int y = 0; y < height; y++)
    {
        for (int x = 0; x < width; x++)
        {
            int index = y * stride + x * 3;
            bytes[index] = (byte)((x + variant * 19) % 256);
            bytes[index + 1] = (byte)((y * 2 + variant * 31) % 256);
            bytes[index + 2] = (byte)((x + y + variant * 53) % 256);
            if (orientation is not null && x < 80 && y > 120)
            {
                bytes[index] = bytes[index + 1] = 15;
                bytes[index + 2] = 245;
            }
        }
    }

    var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, bytes, stride);
    BitmapEncoder encoder;
    if (orientation is ushort value)
    {
        var meta = new BitmapMetadata("jpg");
        meta.SetQuery("/app1/ifd/{ushort=274}", value);
        encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image, null, meta, null));
    }
    else
    {
        encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
    }

    using var stream = new MemoryStream();
    encoder.Save(stream);
    return stream.ToArray();
}

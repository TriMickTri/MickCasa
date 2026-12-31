using Microsoft.Data.Sqlite;

namespace MickCasa.Catalog;

public sealed record Photo(string Path, string Folder, long Length, long Modified, string? Thumbnail, string? Error)
{
    public string Name
    {
        get
        {
            using var trace = global::MickCasa.Catalog.CodeTrace.Enter("get_Name");
            try
            {
                return System.IO.Path.GetFileName(Path);
            }
            catch (Exception traceError)
            {
                trace?.Fail(traceError);
                throw;
            }
        }
    }
    public bool ThumbnailStored { get; init; }
    public DateTime? ModifiedDate => Modified is > 0 and <= 3155378975999999999L
        ? new DateTime(Modified, DateTimeKind.Utc).ToLocalTime() : null;
    public bool IsVideo => IsVideoExtension(System.IO.Path.GetExtension(Path));

    public static bool IsVideoExtension(string extension) =>
        extension.ToLowerInvariant() is ".mp4" or ".m4v" or ".mov" or ".avi" or ".wmv";
}

public sealed record CatalogSnapshot(List<string> Folders, List<Photo> Photos);

public sealed partial class PhotoCatalog
{
    private readonly string connectionString;
    public string DataDirectory { get; }

    public PhotoCatalog(string directory)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("PhotoCatalog");
        try
        {
            DataDirectory = directory;
            Directory.CreateDirectory(directory);
            connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(directory, "catalog.db"),
                ForeignKeys = true,
                DefaultTimeout = 5
            }.ToString();

            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                PRAGMA journal_mode = WAL;
                BEGIN IMMEDIATE;
                CREATE TABLE IF NOT EXISTS settings (
                    key TEXT PRIMARY KEY, value TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS folders (
                    root TEXT NOT NULL COLLATE NOCASE, path TEXT NOT NULL COLLATE NOCASE,
                    PRIMARY KEY (root, path)
                ) WITHOUT ROWID;
                CREATE TABLE IF NOT EXISTS photos (
                    root TEXT NOT NULL COLLATE NOCASE, path TEXT NOT NULL COLLATE NOCASE,
                    folder TEXT NOT NULL COLLATE NOCASE, length INTEGER NOT NULL,
                    modified INTEGER NOT NULL, thumbnail TEXT, error TEXT,
                    PRIMARY KEY (root, path),
                    FOREIGN KEY (root, folder) REFERENCES folders(root, path) ON DELETE CASCADE
                ) WITHOUT ROWID;
                CREATE INDEX IF NOT EXISTS photos_by_folder ON photos(root, folder, path);
                CREATE TABLE IF NOT EXISTS scan_roots (
                    path TEXT PRIMARY KEY COLLATE NOCASE
                ) WITHOUT ROWID;
                INSERT OR IGNORE INTO scan_roots SELECT value FROM settings
                    WHERE key = 'root' AND NOT EXISTS (SELECT 1 FROM settings WHERE key = 'scan_roots_initialized');
                INSERT OR IGNORE INTO scan_roots SELECT DISTINCT root FROM folders
                    WHERE NOT EXISTS (SELECT 1 FROM settings WHERE key = 'scan_roots_initialized');
                INSERT OR IGNORE INTO settings VALUES ('scan_roots_initialized', '1');
                CREATE TABLE IF NOT EXISTS thumbnails (
                    key TEXT PRIMARY KEY, image BLOB NOT NULL
                );
                CREATE TABLE IF NOT EXISTS albums (
                    id INTEGER PRIMARY KEY, name TEXT NOT NULL COLLATE NOCASE UNIQUE
                );
                CREATE TABLE IF NOT EXISTS album_items (
                    album_id INTEGER NOT NULL REFERENCES albums(id) ON DELETE CASCADE,
                    path TEXT NOT NULL COLLATE NOCASE,
                    PRIMARY KEY (album_id, path)
                ) WITHOUT ROWID;
                CREATE TABLE IF NOT EXISTS media_tags (
                    path TEXT NOT NULL COLLATE NOCASE, tag TEXT NOT NULL COLLATE NOCASE,
                    PRIMARY KEY (path, tag)
                ) WITHOUT ROWID;
                CREATE INDEX IF NOT EXISTS album_items_by_path ON album_items(path, album_id);
                CREATE TABLE IF NOT EXISTS media_rotations (
                    path TEXT PRIMARY KEY COLLATE NOCASE,
                    degrees INTEGER NOT NULL CHECK (degrees IN (90, 180, 270))
                ) WITHOUT ROWID;
                CREATE TABLE IF NOT EXISTS favorites (path TEXT PRIMARY KEY COLLATE NOCASE) WITHOUT ROWID;
                CREATE TRIGGER IF NOT EXISTS delete_replaced_thumbnail
                AFTER UPDATE OF thumbnail ON photos
                WHEN OLD.thumbnail IS NOT NEW.thumbnail
                BEGIN
                    DELETE FROM thumbnails WHERE key = OLD.thumbnail;
                END;
                CREATE TRIGGER IF NOT EXISTS delete_removed_thumbnail
                AFTER DELETE ON photos
                BEGIN
                    DELETE FROM thumbnails WHERE key = OLD.thumbnail;
                END;
                COMMIT;
                """;
            command.ExecuteNonQuery();
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    private SqliteConnection Open()
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("Open");
        try
        {
            var connection = new SqliteConnection(connectionString);
            connection.Open();
            return connection;
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    public bool PreparePortable(string bundleDirectory, string photosDirectory)
    {
        using var trace = CodeTrace.Enter();
        try
        {
            string prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(bundleDirectory));
            if (!Path.EndsInDirectorySeparator(prefix)) prefix += Path.DirectorySeparatorChar;

            using var connection = Open();
            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT value FROM settings WHERE key = 'portable_directory'";
            string? previous = command.ExecuteScalar() as string;
            if (previous is not null && !StringComparer.OrdinalIgnoreCase.Equals(previous, prefix))
            {
                command.CommandText = "PRAGMA defer_foreign_keys = ON";
                command.ExecuteNonQuery();
                string staging = $"mickcasa-portable-{Guid.NewGuid():N}/";
                Rebase(previous, staging);
                Rebase(staging, prefix);
            }

            command.Parameters.Clear();
            command.CommandText = "REPLACE INTO settings VALUES ('portable_directory', $prefix)";
            command.Parameters.AddWithValue("$prefix", prefix);
            command.ExecuteNonQuery();
            if (previous is null)
            {
                command.CommandText = "INSERT OR IGNORE INTO scan_roots (path) VALUES ($photos)";
                command.Parameters.AddWithValue("$photos", photosDirectory);
                command.ExecuteNonQuery();
            }
            transaction.Commit();
            return previous is null;

            void Rebase(string source, string target)
            {
                command.Parameters.Clear();
                command.Parameters.AddWithValue("$old", source);
                command.Parameters.AddWithValue("$new", target);
                command.CommandText = """
                    UPDATE folders SET
                        root = $new || substr(root, length($old) + 1),
                        path = $new || substr(path, length($old) + 1)
                    WHERE substr(root, 1, length($old)) = $old COLLATE NOCASE;
                    UPDATE photos SET
                        root = $new || substr(root, length($old) + 1),
                        path = $new || substr(path, length($old) + 1),
                        folder = $new || substr(folder, length($old) + 1)
                    WHERE substr(root, 1, length($old)) = $old COLLATE NOCASE;
                    UPDATE scan_roots SET path = $new || substr(path, length($old) + 1)
                    WHERE substr(path, 1, length($old)) = $old COLLATE NOCASE;
                    UPDATE album_items SET path = $new || substr(path, length($old) + 1)
                    WHERE substr(path, 1, length($old)) = $old COLLATE NOCASE;
                    UPDATE media_tags SET path = $new || substr(path, length($old) + 1)
                    WHERE substr(path, 1, length($old)) = $old COLLATE NOCASE;
                    UPDATE media_rotations SET path = $new || substr(path, length($old) + 1)
                    WHERE substr(path, 1, length($old)) = $old COLLATE NOCASE;
                    UPDATE favorites SET path = $new || substr(path, length($old) + 1)
                    WHERE substr(path, 1, length($old)) = $old COLLATE NOCASE;
                    UPDATE settings SET value = $new || substr(value, length($old) + 1)
                    WHERE key IN ('root', 'folder') AND substr(value, 1, length($old)) = $old COLLATE NOCASE;
                    """;
                command.ExecuteNonQuery();
            }
        }
        catch (Exception error)
        {
            trace?.Fail(error);
            throw;
        }
    }

    public (string? Root, string? Folder) ReadSelection()
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("ReadSelection");
        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT key, value FROM settings";
            using var reader = command.ExecuteReader();
            string? root = null;
            string? folder = null;
            while (reader.Read())
            {
                if (reader.GetString(0) == "root") root = reader.GetString(1);
                if (reader.GetString(0) == "folder") folder = reader.GetString(1);
            }
            return (root, folder);
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    public List<string> ReadRoots()
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("ReadRoots");
        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT path FROM scan_roots ORDER BY path";
            using var reader = command.ExecuteReader();
            var roots = new List<string>();
            while (reader.Read()) roots.Add(reader.GetString(0));
            return roots;
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    public void AddRoots(IReadOnlyList<string> roots)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("AddRoots");
        try
        {
            UpdateRoots(roots, []);
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    public void UpdateRoots(IReadOnlyList<string> added, IReadOnlyList<string> removed)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("UpdateRoots");
        try
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT OR IGNORE INTO scan_roots (path) VALUES ($path)";
            var parameter = command.Parameters.Add("$path", SqliteType.Text);
            foreach (string root in added)
            {
                parameter.Value = root;
                command.ExecuteNonQuery();
            }
            command.CommandText = "DELETE FROM scan_roots WHERE path = $path";
            foreach (string root in removed)
            {
                parameter.Value = root;
                command.ExecuteNonQuery();
            }
            transaction.Commit();
            if (removed.Count > 0)
                ScanLog.Write(DataDirectory, "settings", removed.Select(path => ScanLog.Entry("ROOT_UNTRACKED", path)));
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    public byte[]? ReadThumbnail(string key)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("ReadThumbnail");
        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT image FROM thumbnails WHERE key = $key";
            command.Parameters.AddWithValue("$key", key);
            return (byte[]?)command.ExecuteScalar();
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    public void SaveSelection(string root, string folder)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("SaveSelection");
        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "REPLACE INTO settings VALUES ('root', $root), ('folder', $folder)";
            command.Parameters.AddWithValue("$root", root);
            command.Parameters.AddWithValue("$folder", folder);
            command.ExecuteNonQuery();
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    public CatalogSnapshot Read(string root)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("Read");
        try
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction(deferred: true);
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.Parameters.AddWithValue("$root", root);
            var result = new CatalogSnapshot([], []);
            command.CommandText = "SELECT path FROM folders WHERE root = $root ORDER BY path";
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read()) result.Folders.Add(reader.GetString(0));
            }

            command.CommandText = """
                SELECT path, folder, length, modified, thumbnail, error,
                       EXISTS (SELECT 1 FROM thumbnails WHERE key = photos.thumbnail)
                FROM photos
                WHERE root = $root ORDER BY folder, path
                """;
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    result.Photos.Add(new Photo(reader.GetString(0), reader.GetString(1),
                        reader.GetInt64(2), reader.GetInt64(3),
                        reader.IsDBNull(4) ? null : reader.GetString(4),
                        reader.IsDBNull(5) ? null : reader.GetString(5))
                    {
                        ThumbnailStored = reader.GetBoolean(6)
                    });
                }
            }
            transaction.Commit();
            return result;
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    public void Store(string root, IReadOnlyList<string> folders, IReadOnlyList<Photo> photos,
        IReadOnlyDictionary<string, byte[]> thumbnails)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("Store");
        try
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();
            using var folder = connection.CreateCommand();
            folder.Transaction = transaction;
            folder.CommandText = "INSERT OR IGNORE INTO folders VALUES ($root, $path)";
            folder.Parameters.AddWithValue("$root", root);
            var folderPath = folder.Parameters.Add("$path", SqliteType.Text);
            foreach (var path in folders)
            {
                folderPath.Value = path;
                folder.ExecuteNonQuery();
            }

            using var photo = connection.CreateCommand();
            photo.Transaction = transaction;
            photo.CommandText = """
                INSERT INTO photos VALUES ($root, $path, $folder, $length, $modified, $thumbnail, $error)
                ON CONFLICT(root, path) DO UPDATE SET
                  folder=excluded.folder, length=excluded.length, modified=excluded.modified,
                  thumbnail=excluded.thumbnail, error=excluded.error
                """;
            photo.Parameters.AddWithValue("$root", root);
            var pathParameter = photo.Parameters.Add("$path", SqliteType.Text);
            var parent = photo.Parameters.Add("$folder", SqliteType.Text);
            var length = photo.Parameters.Add("$length", SqliteType.Integer);
            var modified = photo.Parameters.Add("$modified", SqliteType.Integer);
            var thumbnail = photo.Parameters.Add("$thumbnail", SqliteType.Text);
            var error = photo.Parameters.Add("$error", SqliteType.Text);
            foreach (var item in photos)
            {
                pathParameter.Value = item.Path;
                parent.Value = item.Folder;
                length.Value = item.Length;
                modified.Value = item.Modified;
                thumbnail.Value = (object?)item.Thumbnail ?? DBNull.Value;
                error.Value = (object?)item.Error ?? DBNull.Value;
                photo.ExecuteNonQuery();
            }
            if (thumbnails.Count > 0)
            {
                using var blob = connection.CreateCommand();
                blob.Transaction = transaction;
                blob.CommandText = "INSERT INTO thumbnails (key, image) VALUES ($key, $image) ON CONFLICT(key) DO NOTHING";
                var key = blob.Parameters.Add("$key", SqliteType.Text);
                var image = blob.Parameters.Add("$image", SqliteType.Blob);
                foreach (var (thumbnailKey, bytes) in thumbnails)
                {
                    key.Value = thumbnailKey;
                    image.Value = bytes;
                    blob.ExecuteNonQuery();
                }
            }
            transaction.Commit();
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    public void RemoveMissing(string root, IReadOnlyList<string> folders, IReadOnlyList<Photo> photos)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("RemoveMissing");
        try
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.Parameters.AddWithValue("$root", root);
            var path = command.Parameters.Add("$path", SqliteType.Text);
            command.CommandText = "DELETE FROM photos WHERE root = $root AND path = $path";
            foreach (var photo in photos)
            {
                path.Value = photo.Path;
                command.ExecuteNonQuery();
            }

            command.CommandText = "DELETE FROM folders WHERE root = $root AND path = $path";
            foreach (var folder in folders)
            {
                path.Value = folder;
                command.ExecuteNonQuery();
            }
            transaction.Commit();
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }
}

namespace MickCasa.Catalog;

public sealed record Album(long Id, string Name);

public sealed partial class PhotoCatalog
{
    public List<Album> ReadAlbums()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, name FROM albums ORDER BY name";
        using var reader = command.ExecuteReader();
        var albums = new List<Album>();
        while (reader.Read()) albums.Add(new Album(reader.GetInt64(0), reader.GetString(1)));
        return albums;
    }

    public Album SaveAlbum(string name, string? mediaPath = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$name", name);
        command.CommandText = "INSERT INTO albums(name) VALUES ($name) ON CONFLICT(name) DO NOTHING";
        command.ExecuteNonQuery();
        command.CommandText = "SELECT id, name FROM albums WHERE name = $name";
        Album album;
        using (var reader = command.ExecuteReader())
        {
            reader.Read();
            album = new Album(reader.GetInt64(0), reader.GetString(1));
        }
        if (mediaPath is not null)
        {
            command.CommandText = "INSERT OR IGNORE INTO album_items VALUES ($id, $path)";
            command.Parameters.AddWithValue("$id", album.Id);
            command.Parameters.AddWithValue("$path", mediaPath);
            command.ExecuteNonQuery();
        }
        transaction.Commit();
        return album;
    }

    public List<string> ReadAlbumPaths(long id) =>
        ReadOrganizerValues("SELECT path FROM album_items WHERE album_id = $key ORDER BY path", id);

    public List<string> ReadTags(string path) =>
        ReadOrganizerValues("SELECT tag FROM media_tags WHERE path = $key ORDER BY tag", path);

    public List<string> ReadFavorites() =>
        ReadOrganizerValues("SELECT path FROM favorites");

    public void SetFavorite(string path, bool favorite)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = favorite ? "INSERT OR IGNORE INTO favorites VALUES ($path)" : "DELETE FROM favorites WHERE path = $path";
        command.Parameters.AddWithValue("$path", path);
        command.ExecuteNonQuery();
    }

    public List<string> ReadAlbumNames(string path) => ReadOrganizerValues("""
        SELECT albums.name FROM album_items JOIN albums ON albums.id = album_items.album_id
        WHERE album_items.path = $key ORDER BY albums.name
        """, path);

    public Dictionary<string, HashSet<string>> ReadTagIndex()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT tag, path FROM media_tags";
        using var reader = command.ExecuteReader();
        var index = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read())
        {
            string tag = reader.GetString(0);
            if (!index.TryGetValue(tag, out var paths))
                index.Add(tag, paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            paths.Add(reader.GetString(1));
        }
        return index;
    }

    private List<string> ReadOrganizerValues(string sql, object? key = null)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        if (key is not null) command.Parameters.AddWithValue("$key", key);
        using var reader = command.ExecuteReader();
        var values = new List<string>();
        while (reader.Read()) values.Add(reader.GetString(0));
        return values;
    }

    public void SaveTags(string path, IReadOnlyList<string> tags)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$path", path);
        command.CommandText = "DELETE FROM media_tags WHERE path = $path";
        command.ExecuteNonQuery();
        command.CommandText = "INSERT OR IGNORE INTO media_tags VALUES ($path, $tag)";
        var value = command.Parameters.Add("$tag", Microsoft.Data.Sqlite.SqliteType.Text);
        foreach (string tag in tags)
        {
            value.Value = tag;
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    public void SetTag(string path, string tag, bool present)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = present ? "INSERT OR IGNORE INTO media_tags VALUES ($path, $tag)"
            : "DELETE FROM media_tags WHERE path = $path AND tag = $tag";
        command.Parameters.AddWithValue("$path", path);
        command.Parameters.AddWithValue("$tag", tag);
        command.ExecuteNonQuery();
    }

    public void MoveOrganizerPath(string source, string destination)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$source", source);
        command.Parameters.AddWithValue("$destination", destination);
        command.CommandText = """
            INSERT OR IGNORE INTO album_items SELECT album_id, $destination FROM album_items WHERE path = $source;
            INSERT OR IGNORE INTO media_tags SELECT $destination, tag FROM media_tags WHERE path = $source;
            INSERT OR IGNORE INTO media_rotations SELECT $destination, degrees FROM media_rotations WHERE path = $source;
            INSERT OR IGNORE INTO favorites SELECT $destination FROM favorites WHERE path = $source;
            DELETE FROM album_items WHERE path = $source;
            DELETE FROM media_tags WHERE path = $source;
            DELETE FROM media_rotations WHERE path = $source;
            DELETE FROM favorites WHERE path = $source;
            """;
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    public Dictionary<string, int> ReadRotations()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT path, degrees FROM media_rotations";
        using var reader = command.ExecuteReader();
        var rotations = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read()) rotations[reader.GetString(0)] = reader.GetInt32(1);
        return rotations;
    }

    public void SaveRotation(string path, int degrees)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.Parameters.AddWithValue("$path", path);
        if (degrees == 0) command.CommandText = "DELETE FROM media_rotations WHERE path = $path";
        else
        {
            command.CommandText = "REPLACE INTO media_rotations VALUES ($path, $degrees)";
            command.Parameters.AddWithValue("$degrees", degrees);
        }
        command.ExecuteNonQuery();
    }
}

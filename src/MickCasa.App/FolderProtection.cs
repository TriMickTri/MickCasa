using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace MickCasa.App;

internal sealed record FolderProtection(byte[] Salt, byte[] Hash, string[] Paths)
{
    private const int Iterations = 600_000;

    internal static FolderProtection? Load(string directory)
    {
        string path = Path.Combine(directory, "protected-folders.json");
        try
        {
            var value = JsonSerializer.Deserialize<FolderProtection>(File.ReadAllText(path));
            if (value is not { Salt.Length: 16, Hash.Length: 32, Paths: not null } ||
                value.Paths.Any(path => !Path.IsPathFullyQualified(path)))
                throw new InvalidDataException("The protected folders settings are invalid.");
            return value;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    internal static FolderProtection Create(string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        return new FolderProtection(salt, Derive(password, salt), []);
    }

    internal bool Matches(string password) => CryptographicOperations.FixedTimeEquals(Hash, Derive(password, Salt));

    private static byte[] Derive(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);

    internal void Save(string directory)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "protected-folders.json");
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this));
        File.Move(path + ".tmp", path, overwrite: true);
    }
}

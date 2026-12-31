using System.Globalization;
using System.IO;
using System.Windows.Media.Imaging;

namespace MickCasa.Indexing;

public sealed record PhotoDetails(int Width, int Height, DateTime? Taken, string? Camera)
{
    public static PhotoDetails? Read(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnDemand).Frames[0];
            BitmapMetadata? metadata = null;
            try { metadata = frame.Metadata as BitmapMetadata; }
            catch (Exception error) when (PhotoImaging.IsImageError(error)) { }
            string? date = ReadString("/app1/ifd/exif/{ushort=36867}");
            DateTime? taken = DateTime.TryParseExact(date, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var result) ? result : null;
            string? make = ReadString("/app1/ifd/{ushort=271}");
            string? model = ReadString("/app1/ifd/{ushort=272}");
            string? camera = make is not null && model is not null && !model.StartsWith(make, StringComparison.OrdinalIgnoreCase)
                ? $"{make} {model}" : model ?? make;
            return new PhotoDetails(frame.PixelWidth, frame.PixelHeight, taken, camera);

            string? ReadString(string query)
            {
                try
                {
                    var value = (metadata?.GetQuery(query) as string)?.Trim(' ', '\0');
                    return string.IsNullOrWhiteSpace(value) ? null : value;
                }
                catch (Exception error) when (PhotoImaging.IsImageError(error)) { return null; }
            }
        }
        catch (Exception error) when (PhotoImaging.IsImageError(error)) { return null; }
    }
}

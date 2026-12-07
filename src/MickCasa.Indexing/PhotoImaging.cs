using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MickCasa.Indexing;

public sealed class PhotoImaging(string cacheDirectory)
{
    private string CachePath(string key)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("CachePath");
        try
        {
            return Path.Combine(cacheDirectory, key);
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    internal byte[] ReadLegacyThumbnail(string key)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("ReadLegacyThumbnail");
        try
        {
            return File.ReadAllBytes(CachePath(key));
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    public static BitmapSource DecodeThumbnail(byte[] bytes)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("DecodeThumbnail");
        try
        {
            using var stream = new MemoryStream(bytes);
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            frame.Freeze();
            return frame;
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    public BitmapSource LoadLegacyThumbnail(string key)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("LoadLegacyThumbnail");
        try
        {
            return DecodeThumbnail(ReadLegacyThumbnail(key));
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    internal static byte[] CreateThumbnail(string source)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("CreateThumbnail");
        try
        {
            var image = Decode(source, 256);
            BitmapEncoder encoder = Path.GetExtension(source).Equals(".png", StringComparison.OrdinalIgnoreCase)
                ? new PngBitmapEncoder()
                : new JpegBitmapEncoder { QualityLevel = 82 };
            encoder.Frames.Add(BitmapFrame.Create(image, null, null, null));
            using var output = new MemoryStream();
            encoder.Save(output);
            return output.ToArray();
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    internal void DiscardLegacyThumbnail(string? key)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("DiscardLegacyThumbnail");
        try
        {
            if (key is null) return;
            try { File.Delete(CachePath(key)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    public static bool IsImageError(Exception error)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("IsImageError");
        try
        {
            return error is IOException or UnauthorizedAccessException or NotSupportedException
                        or ArgumentException or InvalidOperationException or COMException or FormatException;
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }

    public static BitmapSource Decode(string path, int maximumEdge)
    {
        using var trace = global::MickCasa.Catalog.CodeTrace.Enter("Decode");
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnDemand);
            var frame = decoder.Frames[0];
            int orientation = 1;
            if (decoder is JpegBitmapDecoder)
            {
                try
                {
                    if (frame.Metadata is BitmapMetadata metadata &&
                        metadata.GetQuery("/app1/ifd/{ushort=274}") is ushort value)
                        orientation = value;
                }
                catch (Exception error) when (IsImageError(error))
                {
                    // Bad optional metadata can coexist with valid pixels.
                }
            }

            int width = frame.PixelWidth;
            int height = frame.PixelHeight;
            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = stream;
            image.CacheOption = BitmapCacheOption.OnLoad;
            if (Math.Max(width, height) > maximumEdge)
            {
                if (width >= height) image.DecodePixelWidth = maximumEdge;
                else image.DecodePixelHeight = maximumEdge;
            }
            image.EndInit();

            Matrix matrix = orientation switch
            {
                2 => new(-1, 0, 0, 1, 0, 0),
                3 => new(-1, 0, 0, -1, 0, 0),
                4 => new(1, 0, 0, -1, 0, 0),
                5 => new(0, 1, 1, 0, 0, 0),
                6 => new(0, 1, -1, 0, 0, 0),
                7 => new(0, -1, -1, 0, 0, 0),
                8 => new(0, -1, 1, 0, 0, 0),
                _ => Matrix.Identity
            };
            BitmapSource result = matrix.IsIdentity ? image : new TransformedBitmap(image, new MatrixTransform(matrix));
            result.Freeze();
            return result;
        }
        catch (Exception traceError)
        {
            trace?.Fail(traceError);
            throw;
        }
    }
}

using System.Buffers.Binary;
using System.IO;

namespace MickCasa.Indexing;

public readonly record struct VideoOrientation(int Degrees, double Width, double Height)
{
    public int CorrectionFor(int renderedWidth, int renderedHeight)
    {
        if (Degrees == 0 || renderedWidth <= 0 || renderedHeight <= 0 || Width <= 0 || Height <= 0)
            return 0;
        double rawAspect = Width / Height;
        double renderedAspect = (double)renderedWidth / renderedHeight;
        // Apply quarter turns only when the player still reports the original aspect.
        return Math.Abs(Math.Log(rawAspect)) > 0.05 &&
            Math.Abs(Math.Log(renderedAspect / rawAspect)) < 0.05 ? Degrees : 0;
    }

    public static VideoOrientation Read(string path)
    {
        if (Path.GetExtension(path).ToLowerInvariant() is not (".mp4" or ".m4v" or ".mov"))
            return default;

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            int budget = 4096;
            var movie = FindBox(stream, 0, stream.Length, "moov"u8, ref budget);
            if (movie is null) return default;
            long next = movie.Value.Start;
            Span<byte> type = stackalloc byte[4];
            while (FindBox(stream, next, movie.Value.End, "trak"u8, ref budget) is { } track)
            {
                next = track.End;
                var media = FindBox(stream, track.Start, track.End, "mdia"u8, ref budget);
                if (media is null) continue;
                var handler = FindBox(stream, media.Value.Start, media.Value.End, "hdlr"u8, ref budget);
                if (handler is not { } h || h.End - h.Start < 12) continue;
                stream.Position = h.Start + 8;
                stream.ReadExactly(type);
                if (!type.SequenceEqual("vide"u8)) continue;
                var header = FindBox(stream, track.Start, track.End, "tkhd"u8, ref budget);
                return header is { } box ? ReadTrack(stream, box.Start, box.End) : default;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return default;
    }

    private static VideoOrientation ReadTrack(Stream stream, long start, long end)
    {
        stream.Position = start;
        int offset = stream.ReadByte() switch { 0 => 40, 1 => 52, _ => -1 };
        if (offset < 0 || end - start < offset + 44) return default;
        stream.Position = start + offset;
        Span<byte> matrix = stackalloc byte[44];
        stream.ReadExactly(matrix);
        int a = BinaryPrimitives.ReadInt32BigEndian(matrix);
        int b = BinaryPrimitives.ReadInt32BigEndian(matrix[4..]);
        int c = BinaryPrimitives.ReadInt32BigEndian(matrix[12..]);
        int d = BinaryPrimitives.ReadInt32BigEndian(matrix[16..]);
        const int one = 1 << 16;
        int degrees = (a, b, c, d) switch
        {
            (0, one, -one, 0) => 90,
            (0, -one, one, 0) => 270,
            _ => 0
        };
        return new VideoOrientation(degrees, BinaryPrimitives.ReadUInt32BigEndian(matrix[36..]) / (double)one,
            BinaryPrimitives.ReadUInt32BigEndian(matrix[40..]) / (double)one);
    }

    private static (long Start, long End)? FindBox(Stream stream, long position, long end, ReadOnlySpan<byte> type,
        ref int budget)
    {
        Span<byte> header = stackalloc byte[8];
        while (end - position >= 8 && budget-- > 0)
        {
            stream.Position = position;
            stream.ReadExactly(header);
            ulong length = BinaryPrimitives.ReadUInt32BigEndian(header);
            bool matches = header[4..].SequenceEqual(type);
            int headerLength = 8;
            if (length == 1)
            {
                if (end - position < 16) return null;
                stream.ReadExactly(header);
                length = BinaryPrimitives.ReadUInt64BigEndian(header);
                headerLength = 16;
            }
            else if (length == 0) length = (ulong)(end - position);
            if (length < (ulong)headerLength || length > (ulong)(end - position)) return null;
            long next = position + (long)length;
            if (matches) return (position + headerLength, next);
            position = next;
        }
        return null;
    }
}

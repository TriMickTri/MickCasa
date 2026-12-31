using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace MickCasa.Indexing;

internal static class VideoThumbnail
{
    private const int ThumbnailOnly = 0x00000008;
    private const int ChangedApartmentMode = unchecked((int)0x80010106);

    public static byte[]? Create(string path)
    {
        int initialization = CoInitializeEx(0, 0);
        if (initialization < 0 && initialization != ChangedApartmentMode) return null;

        IShellItemImageFactory? factory = null;
        nint bitmap = 0;
        try
        {
            Guid interfaceId = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName(path, 0, in interfaceId, out factory) < 0 || factory is null ||
                factory.GetImage(new NativeSize(256, 256), ThumbnailOnly, out bitmap) < 0 || bitmap == 0)
                return null;

            var image = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var encoder = new JpegBitmapEncoder { QualityLevel = 82 };
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var output = new MemoryStream();
            encoder.Save(output);
            return output.ToArray();
        }
        catch (Exception error) when (PhotoImaging.IsImageError(error))
        {
            return null;
        }
        finally
        {
            if (bitmap != 0) DeleteObject(bitmap);
            if (factory is not null) Marshal.ReleaseComObject(factory);
            if (initialization >= 0) CoUninitialize();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NativeSize(int Width, int Height);

    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(NativeSize size, int flags, out nint bitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(string path, nint bindContext, in Guid interfaceId,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory? factory);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoInitializeEx(nint reserved, uint mode);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void CoUninitialize();

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern bool DeleteObject(nint handle);
}

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class WebPCodec
{
    private const string Library = "WDWebP.dll";

    public static DecodedImage Decode(string path, int maxWidth, int maxHeight)
    {
        byte[] contents = File.ReadAllBytes(path);
        IntPtr pixels;
        int width, height, originalWidth, originalHeight;
        try
        {
            pixels = DecodeFrameWithSize(contents, (UIntPtr)contents.Length, maxWidth, maxHeight,
                out width, out height, out originalWidth, out originalHeight);
        }
        catch (DllNotFoundException error)
        {
            throw new NotSupportedException("Для просмотра WebP поместите WDWebP.dll рядом с WDImageViewer.exe.", error);
        }
        catch (BadImageFormatException error)
        {
            throw new NotSupportedException("Декодер WebP несовместим с этой архитектурой Windows.", error);
        }

        if (pixels == IntPtr.Zero)
            throw new IOException("Не удалось декодировать файл WebP.");

        try
        {
            int stride = checked(width * 4);
            int size = checked(height * stride);
            var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, size, stride);
            bitmap.Freeze();
            return new DecodedImage(bitmap, originalWidth, originalHeight);
        }
        finally
        {
            FreePixels(pixels);
        }
    }

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    private static extern IntPtr DecodeFrameWithSize(byte[] data, UIntPtr length, int maxWidth, int maxHeight,
        out int width, out int height, out int originalWidth, out int originalHeight);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    private static extern void FreePixels(IntPtr pixels);
}

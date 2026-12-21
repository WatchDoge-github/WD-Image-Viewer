using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// WIC exposes individual GIF rectangles. Keep one composited canvas in memory
// and decode rectangles on demand, without holding the original file open.
internal sealed class GifAnimation
{
    private sealed class Frame
    {
        public readonly BitmapFrame Bitmap;
        public readonly int Width, Height, Left, Top, Disposal, Delay;

        public Frame(BitmapFrame bitmap)
        {
            Bitmap = bitmap;
            Width = bitmap.PixelWidth;
            Height = bitmap.PixelHeight;
            // Metadata access requires the thread on which WIC created the decoder.
            var metadata = bitmap.Metadata as BitmapMetadata;
            Left = Read(metadata, "/imgdesc/Left");
            Top = Read(metadata, "/imgdesc/Top");
            Disposal = Read(metadata, "/grctlext/Disposal");
            int delay = Read(metadata, "/grctlext/Delay");
            Delay = delay < 2 ? 100 : delay * 10;
        }
    }

    private readonly Frame[] frames;
    private readonly int width, height;
    private readonly int[] canvas;
    private int[] pixels;
    private int[] previous;
    private int next;
    private int repeats;
    private int disposal, left, top, frameWidth, frameHeight;

    public int Delay { get; private set; }
    public bool HasNext { get { return frames.Length > 1 && (next < frames.Length || repeats != 0); } }

    public static DecodedImage Decode(string path)
    {
        var animation = new GifAnimation(File.ReadAllBytes(path));
        var bitmap = animation.NextFrame();
        return new DecodedImage(bitmap, animation.width, animation.height, animation.HasNext ? animation : null);
    }

    private GifAnimation(byte[] data)
    {
        if (data.Length < 13) throw new InvalidDataException("Неверный заголовок GIF.");
        var decoder = new GifBitmapDecoder(new MemoryStream(data, false), BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.None);
        width = BitConverter.ToUInt16(data, 6);
        height = BitConverter.ToUInt16(data, 8);
        if (width == 0 || height == 0 || (long)width * height > Int32.MaxValue / 4 || decoder.Frames.Count == 0)
            throw new InvalidDataException("Недопустимый размер GIF.");
        canvas = new int[width * height];
        frames = new Frame[decoder.Frames.Count];
        for (int i = 0; i < frames.Length; ++i) frames[i] = new Frame(decoder.Frames[i]);
        var metadata = decoder.Metadata;
        if (metadata != null && metadata.ContainsQuery("/appext/application"))
        {
            var id = metadata.GetQuery("/appext/application") as byte[];
            var block = metadata.GetQuery("/appext/data") as byte[];
            string name = id == null ? "" : System.Text.Encoding.ASCII.GetString(id);
            if ((name == "NETSCAPE2.0" || name == "ANIMEXTS1.0") && block != null &&
                block.Length >= 4 && block[0] == 3 && block[1] == 1)
            {
                repeats = BitConverter.ToUInt16(block, 2);
                if (repeats == 0) repeats = -1;
            }
        }
    }

    private static int Read(BitmapMetadata metadata, string query)
    {
        return metadata != null && metadata.ContainsQuery(query) ? Convert.ToInt32(metadata.GetQuery(query)) : 0;
    }

    public BitmapSource NextFrame()
    {
        if (next == frames.Length)
        {
            if (repeats > 0) --repeats;
            next = 0;
            Array.Clear(canvas, 0, canvas.Length);
        }
        else if (disposal == 2)
        {
            for (int row = 0; row < frameHeight; ++row)
                Array.Clear(canvas, (top + row) * width + left, frameWidth);
        }
        else if (disposal == 3 && previous != null)
            Array.Copy(previous, canvas, canvas.Length);

        var frame = frames[next++];
        left = frame.Left;
        top = frame.Top;
        frameWidth = frame.Width;
        frameHeight = frame.Height;
        if (left + frameWidth > width || top + frameHeight > height)
            throw new InvalidDataException("Кадр GIF выходит за границы изображения.");
        disposal = frame.Disposal;
        if (disposal == 3)
        {
            if (previous == null) previous = new int[canvas.Length];
            Array.Copy(canvas, previous, canvas.Length);
        }
        Delay = frame.Delay;

        if (pixels == null || pixels.Length < frameWidth * frameHeight)
            pixels = new int[frameWidth * frameHeight];
        var converted = new FormatConvertedBitmap(frame.Bitmap, PixelFormats.Bgra32, null, 0);
        converted.CopyPixels(pixels, frameWidth * 4, 0);
        for (int y = 0, i = 0; y < frameHeight; ++y)
        {
            int destination = (top + y) * width + left;
            for (int x = 0; x < frameWidth; ++x, ++i)
                if ((pixels[i] & 0xff000000) != 0) canvas[destination + x] = pixels[i];
        }

        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, canvas, width * 4);
        bitmap.Freeze();
        return bitmap;
    }
}

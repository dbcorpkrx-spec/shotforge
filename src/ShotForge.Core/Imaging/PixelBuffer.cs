using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ShotForge.Core.Imaging;

/// <summary>
/// Raw BGRA (8 bits per channel, straight alpha) image. Kept independent of WPF types
/// so the capture, stitching and OCR code can run and be tested without a UI thread.
/// Instances are treated as immutable once shared; undo snapshots hold references to them.
/// </summary>
public sealed class PixelBuffer
{
    public int Width { get; }
    public int Height { get; }
    public int Stride => Width * 4;
    public byte[] Data { get; }

    public PixelBuffer(int width, int height, byte[]? data = null)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), width, "Width must be positive.");
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), height, "Height must be positive.");

        long expected = (long)width * height * 4;
        if (data is not null && data.Length != expected)
            throw new ArgumentException($"Expected {expected} bytes for {width}x{height} BGRA, got {data.Length}.", nameof(data));

        Width = width;
        Height = height;
        Data = data ?? new byte[checked((int)expected)];
    }

    public PixelBuffer Clone() => new(Width, Height, (byte[])Data.Clone());

    public static PixelBuffer FromBitmapSource(BitmapSource source)
    {
        BitmapSource converted = source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);

        var buffer = new PixelBuffer(converted.PixelWidth, converted.PixelHeight);
        converted.CopyPixels(buffer.Data, buffer.Stride, 0);
        return buffer;
    }

    public BitmapSource ToBitmapSource()
    {
        var bitmap = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgra32, null, Data, Stride);
        bitmap.Freeze();
        return bitmap;
    }

    public byte[] ToPng()
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(ToBitmapSource()));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    public static PixelBuffer FromPng(byte[] png)
    {
        using var stream = new MemoryStream(png);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        return FromBitmapSource(decoder.Frames[0]);
    }

    public static PixelBuffer FromFile(string path) => FromPng(File.ReadAllBytes(path));

    /// <summary>Copies a sub-rectangle. The rectangle is clamped to the image; an empty result throws.</summary>
    public PixelBuffer Crop(int x, int y, int width, int height)
    {
        int x0 = Math.Clamp(x, 0, Width);
        int y0 = Math.Clamp(y, 0, Height);
        int x1 = Math.Clamp(x + width, 0, Width);
        int y1 = Math.Clamp(y + height, 0, Height);
        int w = x1 - x0, h = y1 - y0;
        if (w <= 0 || h <= 0)
            throw new ArgumentException($"Crop rectangle ({x},{y},{width},{height}) is outside the {Width}x{Height} image.");

        var result = new PixelBuffer(w, h);
        for (int row = 0; row < h; row++)
            Buffer.BlockCopy(Data, ((y0 + row) * Width + x0) * 4, result.Data, row * w * 4, w * 4);
        return result;
    }

    /// <summary>8-bit luminance plane (BT.601 integer weights), one byte per pixel.</summary>
    public byte[] ToGray()
    {
        var gray = new byte[Width * Height];
        for (int i = 0, p = 0; i < gray.Length; i++, p += 4)
            gray[i] = (byte)((Data[p] * 29 + Data[p + 1] * 150 + Data[p + 2] * 77) >> 8);
        return gray;
    }

    /// <summary>
    /// Returns the given region of this image replaced by block-averaged colors.
    /// Used by the Blur tool: with blocks of 8 px or more the original text is not recoverable
    /// from the rendered export, unlike a light Gaussian blur.
    /// </summary>
    public PixelBuffer PixelateRegion(int x, int y, int width, int height, int blockSize)
    {
        if (blockSize < 1) throw new ArgumentOutOfRangeException(nameof(blockSize));
        PixelBuffer region = Crop(x, y, width, height);
        int w = region.Width, h = region.Height;

        for (int by = 0; by < h; by += blockSize)
        {
            for (int bx = 0; bx < w; bx += blockSize)
            {
                int bw = Math.Min(blockSize, w - bx), bh = Math.Min(blockSize, h - by);
                long b = 0, g = 0, r = 0;
                for (int yy = 0; yy < bh; yy++)
                {
                    int offset = ((by + yy) * w + bx) * 4;
                    for (int xx = 0; xx < bw; xx++, offset += 4)
                    {
                        b += region.Data[offset];
                        g += region.Data[offset + 1];
                        r += region.Data[offset + 2];
                    }
                }
                int count = bw * bh;
                byte ab = (byte)(b / count), ag = (byte)(g / count), ar = (byte)(r / count);
                for (int yy = 0; yy < bh; yy++)
                {
                    int offset = ((by + yy) * w + bx) * 4;
                    for (int xx = 0; xx < bw; xx++, offset += 4)
                    {
                        region.Data[offset] = ab;
                        region.Data[offset + 1] = ag;
                        region.Data[offset + 2] = ar;
                        region.Data[offset + 3] = 255;
                    }
                }
            }
        }
        return region;
    }
}

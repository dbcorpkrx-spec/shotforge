using ShotForge.Core.Imaging;

namespace ShotForge.Tests;

internal static class TestImages
{
    /// <summary>
    /// A tall deterministic "page": random colored blocks and text-like stripes, so every
    /// horizontal band is unique and the stitcher has real texture to align on.
    /// </summary>
    public static PixelBuffer TallPage(int width, int height, int seed = 7)
    {
        var rng = new Random(seed);
        var page = new PixelBuffer(width, height);

        // Light background.
        for (int i = 0; i < page.Data.Length; i += 4)
        {
            page.Data[i] = 245; page.Data[i + 1] = 245; page.Data[i + 2] = 245; page.Data[i + 3] = 255;
        }

        // Lines of "text": short dark runs of random width and gray level.
        for (int y = 6; y < height - 6; y += 14)
        {
            int x = 8;
            while (x < width - 12)
            {
                int run = rng.Next(4, 28);
                byte shade = (byte)rng.Next(20, 140);
                for (int yy = y; yy < y + 8 && yy < height; yy++)
                    for (int xx = x; xx < Math.Min(x + run, width); xx++)
                        SetGray(page, xx, yy, shade);
                x += run + rng.Next(3, 10);
            }
        }
        return page;
    }

    /// <summary>The visible window of a scrolled page: rows [offset, offset + frameHeight).</summary>
    public static PixelBuffer Window(PixelBuffer page, int offset, int frameHeight) =>
        page.Crop(0, offset, page.Width, frameHeight);

    public static void SetGray(PixelBuffer buffer, int x, int y, byte value)
    {
        int i = (y * buffer.Width + x) * 4;
        buffer.Data[i] = value; buffer.Data[i + 1] = value; buffer.Data[i + 2] = value; buffer.Data[i + 3] = 255;
    }

    public static bool SamePixels(PixelBuffer a, PixelBuffer b) =>
        a.Width == b.Width && a.Height == b.Height && a.Data.AsSpan().SequenceEqual(b.Data);

    /// <summary>Copy of a frame with the first rows overwritten by a constant "sticky header".</summary>
    public static PixelBuffer WithHeader(PixelBuffer frame, int headerRows, byte shade)
    {
        PixelBuffer copy = frame.Clone();
        for (int y = 0; y < headerRows; y++)
            for (int x = 0; x < copy.Width; x++)
                SetGray(copy, x, y, shade);
        return copy;
    }
}

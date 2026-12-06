using ShotForge.Core.Capture;
using ShotForge.Core.Imaging;

namespace ShotForge.Tests;

public class VerticalStitcherTests
{
    private const int Width = 320;
    private const int FrameHeight = 400;

    [Fact]
    public void Reassembles_a_page_scrolled_by_a_constant_step()
    {
        PixelBuffer page = TestImages.TallPage(Width, 2000);
        var stitcher = new VerticalStitcher(TestImages.Window(page, 0, FrameHeight));

        for (int offset = 130; offset + FrameHeight <= page.Height; offset += 130)
            Assert.Equal(StitchStatus.Appended, stitcher.Add(TestImages.Window(page, offset, FrameHeight)));

        PixelBuffer result = stitcher.ToBuffer();
        PixelBuffer expected = page.Crop(0, 0, Width, result.Height);
        Assert.True(TestImages.SamePixels(expected, result), "stitched image differs from the original page");
        Assert.Equal(130 * 12 + FrameHeight, result.Height);
    }

    [Fact]
    public void Handles_uneven_scroll_distances()
    {
        PixelBuffer page = TestImages.TallPage(Width, 3000, seed: 21);
        int[] offsets = { 0, 97, 241, 300, 512, 640, 903, 1100, 1180, 1400 };

        var stitcher = new VerticalStitcher(TestImages.Window(page, offsets[0], FrameHeight));
        foreach (int offset in offsets.Skip(1))
            Assert.Equal(StitchStatus.Appended, stitcher.Add(TestImages.Window(page, offset, FrameHeight)));

        PixelBuffer result = stitcher.ToBuffer();
        Assert.Equal(offsets[^1] + FrameHeight, result.Height);
        Assert.True(TestImages.SamePixels(page.Crop(0, 0, Width, result.Height), result));
    }

    [Fact]
    public void Reports_no_movement_when_the_frame_is_identical()
    {
        PixelBuffer page = TestImages.TallPage(Width, 1200);
        PixelBuffer frame = TestImages.Window(page, 400, FrameHeight);
        var stitcher = new VerticalStitcher(frame);

        Assert.Equal(StitchStatus.NoMovement, stitcher.Add(frame.Clone()));
        Assert.Equal(FrameHeight, stitcher.Height);
    }

    [Fact]
    public void Sticky_header_is_kept_only_once()
    {
        PixelBuffer page = TestImages.TallPage(Width, 2000, seed: 3);
        const int headerRows = 50;
        const byte headerShade = 60;

        PixelBuffer Frame(int offset) => TestImages.WithHeader(TestImages.Window(page, offset, FrameHeight), headerRows, headerShade);

        var stitcher = new VerticalStitcher(Frame(0));
        for (int offset = 120; offset <= 1200; offset += 120)
            Assert.Equal(StitchStatus.Appended, stitcher.Add(Frame(offset)));

        PixelBuffer result = stitcher.ToBuffer();

        // Expected: the original page with the header painted over the first frame only.
        PixelBuffer expected = TestImages.WithHeader(page.Crop(0, 0, Width, result.Height), headerRows, headerShade);
        Assert.True(TestImages.SamePixels(expected, result), "a sticky header leaked into the middle of the stitched image");
    }

    [Fact]
    public void Reports_no_match_when_the_content_jumped_past_the_overlap()
    {
        PixelBuffer page = TestImages.TallPage(Width, 3000, seed: 5);
        var stitcher = new VerticalStitcher(TestImages.Window(page, 0, FrameHeight));

        // 900 px forward with a 400 px frame: nothing in common with the previous frame.
        Assert.Equal(StitchStatus.NoMatch, stitcher.Add(TestImages.Window(page, 900, FrameHeight)));
        Assert.Equal(FrameHeight, stitcher.Height);
    }

    [Fact]
    public void Rejects_a_frame_with_different_dimensions()
    {
        var stitcher = new VerticalStitcher(new PixelBuffer(100, 200));
        Assert.Throws<ArgumentException>(() => stitcher.Add(new PixelBuffer(100, 150)));
    }

    [Fact]
    public void Repetitive_content_prefers_the_previous_scroll_distance()
    {
        // Horizontal stripes every 20 px: shifts of 20, 40, ... 100 all fit equally well. Whole frames that differ
        // by a multiple of the period are genuinely identical, so this is tested on the alignment function itself.
        byte[] stripes = new byte[Width * FrameHeight];
        for (int y = 0; y < FrameHeight; y++)
            for (int x = 0; x < Width; x++)
                stripes[y * Width + x] = (byte)((y % 20) < 10 ? 40 + (x % 50) : 230);

        Assert.Equal(100, VerticalStitcher.FindShift(stripes, stripes, Width, FrameHeight, expectedShift: 100));
        Assert.Equal(40, VerticalStitcher.FindShift(stripes, stripes, Width, FrameHeight, expectedShift: 40));
        // Nothing to go on: the smallest candidate wins, deterministically.
        Assert.Equal(20, VerticalStitcher.FindShift(stripes, stripes, Width, FrameHeight, expectedShift: -1));
    }

    [Fact]
    public void A_one_pixel_horizontal_rule_cannot_fool_the_alignment()
    {
        // Thin full-width rules on a mostly flat page: with sampling that skips rows, a shift off by one pixel
        // can look perfect when the rule falls on a skipped row.
        var page = new PixelBuffer(Width, 1600);
        for (int i = 0; i < page.Data.Length; i += 4)
        { page.Data[i] = page.Data[i + 1] = page.Data[i + 2] = 250; page.Data[i + 3] = 255; }

        var rng = new Random(2);
        for (int y = 3; y < 1600; y += rng.Next(9, 31))
            for (int x = 0; x < Width; x++)
                TestImages.SetGray(page, x, y, 30);

        var stitcher = new VerticalStitcher(TestImages.Window(page, 0, FrameHeight));
        for (int offset = 111; offset + FrameHeight <= 1600; offset += 111)
            Assert.Equal(StitchStatus.Appended, stitcher.Add(TestImages.Window(page, offset, FrameHeight)));

        PixelBuffer result = stitcher.ToBuffer();
        Assert.True(TestImages.SamePixels(page.Crop(0, 0, Width, result.Height), result));
    }
}

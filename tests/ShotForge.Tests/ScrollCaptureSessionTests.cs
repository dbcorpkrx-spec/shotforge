using ShotForge.Core.Capture;
using ShotForge.Core.Imaging;

namespace ShotForge.Tests;

public class ScrollCaptureSessionTests
{
    private const int Width = 300;
    private const int FrameHeight = 400;

    /// <summary>A fake scrollable window: each wheel notch moves 60 px until the end of the page.</summary>
    private sealed class FakePage
    {
        private readonly PixelBuffer _page;
        public int Offset { get; private set; }
        public int GrabCount { get; private set; }

        public FakePage(int pageHeight, int seed = 9) => _page = TestImages.TallPage(Width, pageHeight, seed);
        public PixelBuffer FullPage => _page;

        public PixelBuffer Grab()
        {
            GrabCount++;
            return TestImages.Window(_page, Offset, FrameHeight);
        }

        public void Scroll(int notches) => Offset = Math.Min(_page.Height - FrameHeight, Offset + notches * 60);
    }

    private static ScrollOptions FastOptions => new() { SettleDelay = TimeSpan.Zero };

    [Fact]
    public void Captures_the_whole_page_and_stops_at_the_end()
    {
        var fake = new FakePage(pageHeight: 1800);

        ScrollResult result = ScrollCaptureSession.Run(fake.Grab, fake.Scroll, FastOptions, CancellationToken.None);

        Assert.True(result.ReachedEnd, result.StopReason);
        Assert.Equal(1800, result.Image.Height);
        Assert.True(TestImages.SamePixels(fake.FullPage, result.Image));
    }

    [Fact]
    public void A_page_shorter_than_one_frame_ends_after_the_first_attempt()
    {
        var fake = new FakePage(pageHeight: FrameHeight);

        ScrollResult result = ScrollCaptureSession.Run(fake.Grab, fake.Scroll, FastOptions, CancellationToken.None);

        Assert.True(result.ReachedEnd);
        Assert.Equal(FrameHeight, result.Image.Height);
        Assert.Equal(1, result.Frames);
    }

    [Fact]
    public void Honors_the_frame_limit_and_reports_why_it_stopped()
    {
        var fake = new FakePage(pageHeight: 6000);

        ScrollResult result = ScrollCaptureSession.Run(fake.Grab, fake.Scroll, FastOptions with { MaxFrames = 4 }, CancellationToken.None);

        Assert.False(result.ReachedEnd);
        Assert.Equal(4, result.Frames);
        Assert.Contains("Limite", result.StopReason);
    }

    [Fact]
    public void Cancellation_returns_the_frames_captured_so_far()
    {
        var fake = new FakePage(pageHeight: 6000);
        using var cts = new CancellationTokenSource();

        ScrollResult result = ScrollCaptureSession.Run(
            fake.Grab,
            notches => { fake.Scroll(notches); if (fake.GrabCount >= 3) cts.Cancel(); },
            FastOptions,
            cts.Token);

        Assert.False(result.ReachedEnd);
        Assert.True(result.Image.Height > FrameHeight);
        Assert.Contains("Interrompido", result.StopReason);
        Assert.True(TestImages.SamePixels(fake.FullPage.Crop(0, 0, Width, result.Image.Height), result.Image));
    }

    [Fact]
    public void Keeps_one_notch_when_a_single_notch_already_scrolls_far()
    {
        // 150 px per notch on a 400 px frame: two notches would be 300 px, beyond the matchable overlap.
        var page = TestImages.TallPage(Width, 2400, seed: 13);
        int offset = 0;

        PixelBuffer Grab() => TestImages.Window(page, offset, FrameHeight);
        void Scroll(int notches) => offset = Math.Min(page.Height - FrameHeight, offset + notches * 150);

        ScrollResult result = ScrollCaptureSession.Run(Grab, Scroll, FastOptions, CancellationToken.None);

        Assert.True(result.ReachedEnd, result.StopReason);
        Assert.True(TestImages.SamePixels(page, result.Image));
    }

    [Fact]
    public void Raises_the_notch_count_when_each_notch_scrolls_only_a_little()
    {
        // 20 px per notch: at one notch per step this page would need ~100 frames. Measuring the distance
        // and scaling the step up keeps the capture fast.
        var page = TestImages.TallPage(Width, 2400, seed: 17);
        int offset = 0;

        PixelBuffer Grab() => TestImages.Window(page, offset, FrameHeight);
        void Scroll(int notches) => offset = Math.Min(page.Height - FrameHeight, offset + notches * 20);

        ScrollResult result = ScrollCaptureSession.Run(Grab, Scroll, FastOptions, CancellationToken.None);

        Assert.True(result.ReachedEnd, result.StopReason);
        Assert.True(TestImages.SamePixels(page, result.Image));
        Assert.True(result.Frames <= 25, $"used {result.Frames} frames; the step never scaled up");
    }
}

using ShotForge.Core.Imaging;

namespace ShotForge.Core.Capture;

public sealed record ScrollOptions
{
    public int MaxFrames { get; init; } = 120;
    public int MaxHeightPixels { get; init; } = 40_000;
    public TimeSpan SettleDelay { get; init; } = TimeSpan.FromMilliseconds(320);
    /// <summary>Starts with a single notch: the first step is blind, and too large a jump cannot be aligned.</summary>
    public int InitialWheelNotches { get; init; } = 1;
}

public sealed record ScrollResult(PixelBuffer Image, int Frames, bool ReachedEnd, string? StopReason);

/// <summary>
/// Drives a scrolling capture: grab a frame, scroll, grab again, and stitch. Screen access and scrolling are
/// injected as delegates so the loop can be tested with a synthetic page.
/// </summary>
public static class ScrollCaptureSession
{
    private const double TargetScrollFraction = 0.35;
    private const int MaxNotches = 15;

    public static ScrollResult Run(
        Func<PixelBuffer> grabFrame,
        Action<int> scrollDown,
        ScrollOptions options,
        CancellationToken cancel,
        Action<int, int>? progress = null)
    {
        var stitcher = new VerticalStitcher(grabFrame());
        int notches = options.InitialWheelNotches;
        string? stopReason = null;
        bool reachedEnd = false;

        try
        {
            while (true)
            {
                if (stitcher.FrameCount >= options.MaxFrames) { stopReason = $"Limite de {options.MaxFrames} quadros atingido."; break; }
                if (stitcher.Height >= options.MaxHeightPixels) { stopReason = $"Limite de {options.MaxHeightPixels} px de altura atingido."; break; }

                cancel.ThrowIfCancellationRequested();
                int notchesUsed = notches;
                scrollDown(notchesUsed);
                Wait(options.SettleDelay, cancel);

                StitchStatus status = stitcher.Add(grabFrame());

                if (status == StitchStatus.NoMovement)
                {
                    // Smooth-scrolling pages may not have moved yet; look once more before declaring the end.
                    Wait(options.SettleDelay, cancel);
                    status = stitcher.Add(grabFrame());
                    if (status == StitchStatus.NoMovement) { reachedEnd = true; break; }
                }

                if (status == StitchStatus.NoMatch)
                {
                    stopReason = "Não foi possível alinhar o próximo quadro (conteúdo animado ou rolagem grande demais).";
                    break;
                }

                progress?.Invoke(stitcher.FrameCount, stitcher.Height);

                // Measure how far one wheel notch really scrolls in this window, then pick the notch count that
                // moves about 35% of the frame: enough overlap to align, few enough frames to stay fast.
                double pixelsPerNotch = stitcher.LastShift / (double)notchesUsed;
                notches = Math.Clamp((int)Math.Floor(stitcher.FrameHeight * TargetScrollFraction / pixelsPerNotch), 1, MaxNotches);
            }
        }
        catch (OperationCanceledException)
        {
            // Stopping early is a normal outcome: keep everything stitched so far.
            stopReason = "Interrompido pelo usuário.";
        }

        return new ScrollResult(stitcher.ToBuffer(), stitcher.FrameCount, reachedEnd, stopReason);
    }

    private static void Wait(TimeSpan delay, CancellationToken cancel)
    {
        if (cancel.WaitHandle.WaitOne(delay)) cancel.ThrowIfCancellationRequested();
    }
}

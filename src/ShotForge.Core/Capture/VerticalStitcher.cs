using ShotForge.Core.Imaging;

namespace ShotForge.Core.Capture;

public enum StitchStatus
{
    /// <summary>New rows were found and appended.</summary>
    Appended,
    /// <summary>The frame is identical to the previous one: the page stopped scrolling (reached the end).</summary>
    NoMovement,
    /// <summary>The frame could not be aligned with the previous one (animation, jump larger than the overlap, blank page).</summary>
    NoMatch,
}

/// <summary>
/// Builds one tall image out of successive screenshots of a vertically scrolling area.
///
/// Alignment works on a horizontal strip taken from the upper-middle of each new frame and searches
/// for it inside the previous frame. Matching a strip, instead of the whole frame, keeps the result
/// correct when the page has a sticky header or footer: those rows never move, so they would
/// otherwise pull the match toward "no scroll".
/// </summary>
public sealed class VerticalStitcher
{
    // Strip positions tried in order, as fractions of the frame height. A strip at 0.30 can follow a scroll of up to
    // ~54% of the frame; the higher ones reach further (0.15: ~69%, 0.05: ~81%) and are only tried when the first fail.
    // A blank strip is skipped: it would match anywhere and give a wrong shift.
    private static readonly double[] StripTops = { 0.30, 0.45, 0.15, 0.05 };
    private const double StripHeightFraction = 0.14;
    private const double MinStripStdDev = 6.0;
    private const double MaxMeanDifference = 4.0;
    private const double IdenticalThreshold = 0.6;

    // Columns can be subsampled (the shift is vertical), but every row must be compared: a 1 px horizontal
    // line on a skipped row would make a wrong shift look perfect.
    private const int ColumnStep = 2;
    private const int RowStep = 1;

    private readonly int _width;
    private readonly int _frameHeight;
    private byte[] _data;
    private int _height;
    private byte[] _previousGray;
    private int _expectedShift = -1;

    public int Width => _width;
    public int Height => _height;
    public int FrameHeight => _frameHeight;
    public int FrameCount { get; private set; } = 1;

    public VerticalStitcher(PixelBuffer firstFrame)
    {
        _width = firstFrame.Width;
        _frameHeight = firstFrame.Height;
        _data = new byte[Math.Max(firstFrame.Data.Length * 4, 1)];
        Buffer.BlockCopy(firstFrame.Data, 0, _data, 0, firstFrame.Data.Length);
        _height = firstFrame.Height;
        _previousGray = firstFrame.ToGray();
    }

    /// <summary>Pixels the content moved in the most recent successful <see cref="Add"/>.</summary>
    public int LastShift { get; private set; }

    public StitchStatus Add(PixelBuffer frame)
    {
        if (frame.Width != _width || frame.Height != _frameHeight)
            throw new ArgumentException($"Frame is {frame.Width}x{frame.Height}, expected {_width}x{_frameHeight}.", nameof(frame));

        byte[] gray = frame.ToGray();

        if (MeanAbsDifference(_previousGray, gray) < IdenticalThreshold)
            return StitchStatus.NoMovement;

        int shift = FindShift(_previousGray, gray, _width, _frameHeight, _expectedShift);
        if (shift <= 0) return StitchStatus.NoMatch;

        // The bottom `shift` rows of the new frame are the content that was not visible before.
        int newRowsBytes = shift * _width * 4;
        EnsureCapacity(_height * _width * 4 + newRowsBytes);
        Buffer.BlockCopy(frame.Data, (_frameHeight - shift) * _width * 4, _data, _height * _width * 4, newRowsBytes);
        _height += shift;

        _previousGray = gray;
        _expectedShift = shift;
        LastShift = shift;
        FrameCount++;
        return StitchStatus.Appended;
    }

    public PixelBuffer ToBuffer()
    {
        var result = new byte[_height * _width * 4];
        Buffer.BlockCopy(_data, 0, result, 0, result.Length);
        return new PixelBuffer(_width, _height, result);
    }

    private void EnsureCapacity(int required)
    {
        if (required <= _data.Length) return;
        Array.Resize(ref _data, Math.Max(required, _data.Length * 2));
    }

    /// <summary>
    /// Returns how many pixels the content moved up between <paramref name="previous"/> and <paramref name="next"/>,
    /// or -1 when no convincing alignment exists. <paramref name="expectedShift"/> breaks ties in repetitive
    /// content (table rows, lined paper) in favor of the scroll distance seen last time.
    /// </summary>
    public static int FindShift(byte[] previous, byte[] next, int width, int height, int expectedShift)
    {
        int stripHeight = Math.Max(8, (int)(height * StripHeightFraction));
        if (height < stripHeight * 3) return -1;

        foreach (double fraction in StripTops)
        {
            int top = (int)(height * fraction);
            if (top + stripHeight >= height) continue;
            if (StdDev(next, width, top, stripHeight) < MinStripStdDev) continue;

            int sampledColumns = (width + ColumnStep - 1) / ColumnStep;
            int sampledRows = (stripHeight + RowStep - 1) / RowStep;
            double sampleCount = (double)sampledColumns * sampledRows;

            double bestScore = double.MaxValue;
            int bestShift = -1;
            double bestMean = double.MaxValue;

            // The strip sits at `top` in the new frame, so in the previous frame it is at top + shift.
            for (int shift = 1; top + shift + stripHeight <= height; shift++)
            {
                double penalty = expectedShift > 0 ? 0.5 * Math.Abs(shift - expectedShift) / height : 0;
                double limit = (bestScore - penalty) * sampleCount;
                if (limit <= 0) continue;

                double sum = 0;
                bool abandoned = false;
                for (int r = 0; r < stripHeight && !abandoned; r += RowStep)
                {
                    int nextRow = (top + r) * width;
                    int prevRow = (top + shift + r) * width;
                    for (int c = 0; c < width; c += ColumnStep)
                        sum += Math.Abs(next[nextRow + c] - previous[prevRow + c]);
                    if (sum > limit) abandoned = true;
                }
                if (abandoned) continue;

                double mean = sum / sampleCount;
                double score = mean + penalty;
                if (score < bestScore) { bestScore = score; bestShift = shift; bestMean = mean; }
            }

            if (bestShift > 0 && bestMean <= MaxMeanDifference) return bestShift;
            // No good match for this strip: either the scroll was larger than this strip can follow, or the
            // content changed. A higher strip reaches further, so try the next one before giving up.
        }
        return -1;
    }

    private static double MeanAbsDifference(byte[] a, byte[] b)
    {
        long sum = 0;
        int count = 0;
        for (int i = 0; i < a.Length; i += 7)
        {
            sum += Math.Abs(a[i] - b[i]);
            count++;
        }
        return count == 0 ? 0 : (double)sum / count;
    }

    private static double StdDev(byte[] gray, int width, int top, int rows)
    {
        double sum = 0, sumSquares = 0;
        int count = 0;
        for (int r = 0; r < rows; r += RowStep)
        {
            int rowStart = (top + r) * width;
            for (int c = 0; c < width; c += ColumnStep)
            {
                double v = gray[rowStart + c];
                sum += v;
                sumSquares += v * v;
                count++;
            }
        }
        double mean = sum / count;
        return Math.Sqrt(Math.Max(0, sumSquares / count - mean * mean));
    }
}

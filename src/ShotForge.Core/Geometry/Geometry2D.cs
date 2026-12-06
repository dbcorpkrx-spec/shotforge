namespace ShotForge.Core.Geometry;

public readonly record struct PointD(double X, double Y)
{
    public static PointD operator +(PointD a, PointD b) => new(a.X + b.X, a.Y + b.Y);
    public static PointD operator -(PointD a, PointD b) => new(a.X - b.X, a.Y - b.Y);
    public double DistanceTo(PointD other) => Math.Sqrt((X - other.X) * (X - other.X) + (Y - other.Y) * (Y - other.Y));
}

public readonly record struct RectD(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public PointD Center => new(X + Width / 2, Y + Height / 2);

    public static RectD FromPoints(PointD a, PointD b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    public bool Contains(PointD p) => p.X >= X && p.X <= Right && p.Y >= Y && p.Y <= Bottom;

    public RectD Inflate(double amount) => new(X - amount, Y - amount, Width + amount * 2, Height + amount * 2);

    public bool IntersectsWith(RectD other) =>
        other.X < Right && other.Right > X && other.Y < Bottom && other.Bottom > Y;

    /// <summary>Intersection with another rectangle, or null when they do not overlap.</summary>
    public RectD? Intersect(RectD other)
    {
        double x0 = Math.Max(X, other.X), y0 = Math.Max(Y, other.Y);
        double x1 = Math.Min(Right, other.Right), y1 = Math.Min(Bottom, other.Bottom);
        return x1 > x0 && y1 > y0 ? new RectD(x0, y0, x1 - x0, y1 - y0) : null;
    }
}

/// <summary>Integer pixel rectangle used for screen coordinates (can have negative origin on multi-monitor setups).</summary>
public readonly record struct RectI(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool Contains(int x, int y) => x >= X && x < Right && y >= Y && y < Bottom;

    public RectI? Intersect(RectI other)
    {
        int x0 = Math.Max(X, other.X), y0 = Math.Max(Y, other.Y);
        int x1 = Math.Min(Right, other.Right), y1 = Math.Min(Bottom, other.Bottom);
        return x1 > x0 && y1 > y0 ? new RectI(x0, y0, x1 - x0, y1 - y0) : null;
    }
}

public static class Geometry2D
{
    public static double DistanceToSegment(PointD p, PointD a, PointD b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double lengthSquared = dx * dx + dy * dy;
        if (lengthSquared < 1e-12) return p.DistanceTo(a);

        double t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lengthSquared, 0, 1);
        return p.DistanceTo(new PointD(a.X + t * dx, a.Y + t * dy));
    }

    /// <summary>Ramer-Douglas-Peucker simplification (iterative, so long pen strokes cannot overflow the stack).</summary>
    public static List<PointD> Simplify(IReadOnlyList<PointD> points, double tolerance)
    {
        if (points.Count < 3) return points.ToList();

        var keep = new bool[points.Count];
        keep[0] = keep[^1] = true;
        var pending = new Stack<(int First, int Last)>();
        pending.Push((0, points.Count - 1));

        while (pending.Count > 0)
        {
            var (first, last) = pending.Pop();
            double farthest = 0;
            int farthestIndex = -1;
            for (int i = first + 1; i < last; i++)
            {
                double distance = DistanceToSegment(points[i], points[first], points[last]);
                if (distance > farthest) { farthest = distance; farthestIndex = i; }
            }
            if (farthestIndex >= 0 && farthest > tolerance)
            {
                keep[farthestIndex] = true;
                pending.Push((first, farthestIndex));
                pending.Push((farthestIndex, last));
            }
        }

        var result = new List<PointD>();
        for (int i = 0; i < points.Count; i++)
            if (keep[i]) result.Add(points[i]);
        return result;
    }
}

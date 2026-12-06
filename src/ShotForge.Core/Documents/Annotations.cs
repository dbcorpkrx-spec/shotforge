using System.Text.Json;
using System.Text.Json.Serialization;
using ShotForge.Core.Geometry;

namespace ShotForge.Core.Documents;

/// <summary>
/// One editable mark drawn over the captured image. Coordinates are image pixels, never screen
/// pixels, so zooming the editor does not change the stored values.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(ArrowAnnotation), "arrow")]
[JsonDerivedType(typeof(LineAnnotation), "line")]
[JsonDerivedType(typeof(RectAnnotation), "rect")]
[JsonDerivedType(typeof(EllipseAnnotation), "ellipse")]
[JsonDerivedType(typeof(HighlightAnnotation), "highlight")]
[JsonDerivedType(typeof(BlurAnnotation), "blur")]
[JsonDerivedType(typeof(PenAnnotation), "pen")]
[JsonDerivedType(typeof(TextAnnotation), "text")]
[JsonDerivedType(typeof(StepAnnotation), "step")]
public abstract class Annotation
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        IncludeFields = false,
    };

    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Color as #AARRGGBB or #RRGGBB.</summary>
    public string Color { get; set; } = "#FFE53935";

    public double StrokeWidth { get; set; } = 4;

    [JsonIgnore] public abstract RectD Bounds { get; }

    /// <summary>Points the user can drag to resize or reshape the annotation.</summary>
    [JsonIgnore] public virtual IReadOnlyList<PointD> Handles => Array.Empty<PointD>();

    public abstract bool HitTest(PointD point, double tolerance);

    public abstract void Translate(double dx, double dy);

    /// <summary>Called once when a handle drag starts, so shapes can remember the fixed opposite corner.</summary>
    public virtual void BeginResize(int handleIndex) { }

    public virtual void MoveHandle(int handleIndex, PointD to) { }

    public Annotation Clone()
    {
        string json = JsonSerializer.Serialize(this, typeof(Annotation), JsonOptions);
        return JsonSerializer.Deserialize<Annotation>(json, JsonOptions)!;
    }

    public static string SerializeList(IEnumerable<Annotation> annotations) =>
        JsonSerializer.Serialize(annotations.ToList(), JsonOptions);

    public static List<Annotation> DeserializeList(string json) =>
        JsonSerializer.Deserialize<List<Annotation>>(json, JsonOptions) ?? new List<Annotation>();
}

/// <summary>Shared behavior for annotations defined by a start and an end point.</summary>
public abstract class TwoPointAnnotation : Annotation
{
    public PointD Start { get; set; }
    public PointD End { get; set; }

    protected virtual double ExtraBounds => 0;

    [JsonIgnore]
    public override RectD Bounds =>
        RectD.FromPoints(Start, End).Inflate(StrokeWidth / 2 + ExtraBounds);

    [JsonIgnore]
    public override IReadOnlyList<PointD> Handles => new[] { Start, End };

    public override bool HitTest(PointD point, double tolerance) =>
        Geometry2D.DistanceToSegment(point, Start, End) <= tolerance + StrokeWidth / 2;

    public override void Translate(double dx, double dy)
    {
        Start = new PointD(Start.X + dx, Start.Y + dy);
        End = new PointD(End.X + dx, End.Y + dy);
    }

    public override void MoveHandle(int handleIndex, PointD to)
    {
        if (handleIndex == 0) Start = to;
        else if (handleIndex == 1) End = to;
    }
}

public sealed class LineAnnotation : TwoPointAnnotation { }

public sealed class ArrowAnnotation : TwoPointAnnotation
{
    /// <summary>Length of the arrow head in pixels for a given stroke width.</summary>
    public static double HeadLength(double strokeWidth) => Math.Max(12, strokeWidth * 4);

    protected override double ExtraBounds => HeadLength(StrokeWidth) / 2;
}

/// <summary>Shared behavior for annotations defined by a rectangle (four corner handles).</summary>
public abstract class BoxAnnotation : Annotation
{
    private PointD _resizeAnchor;

    public RectD Rect { get; set; }

    [JsonIgnore] public override RectD Bounds => Rect.Inflate(StrokeWidth / 2);

    [JsonIgnore]
    public override IReadOnlyList<PointD> Handles => new[]
    {
        new PointD(Rect.X, Rect.Y),
        new PointD(Rect.Right, Rect.Y),
        new PointD(Rect.Right, Rect.Bottom),
        new PointD(Rect.X, Rect.Bottom),
    };

    public override void Translate(double dx, double dy) =>
        Rect = new RectD(Rect.X + dx, Rect.Y + dy, Rect.Width, Rect.Height);

    public override void BeginResize(int handleIndex) =>
        _resizeAnchor = Handles[(handleIndex + 2) % 4];

    // The rectangle is rebuilt from the fixed anchor each time, so dragging a corner past the
    // opposite one flips the shape instead of producing a negative size.
    public override void MoveHandle(int handleIndex, PointD to) =>
        Rect = RectD.FromPoints(_resizeAnchor, to);

    protected bool NearBorder(PointD p, double tolerance)
    {
        double slack = tolerance + StrokeWidth / 2;
        RectD outer = Rect.Inflate(slack);
        if (!outer.Contains(p)) return false;
        RectD inner = Rect.Inflate(-slack);
        return inner.Width <= 0 || inner.Height <= 0 || !inner.Contains(p);
    }
}

public sealed class RectAnnotation : BoxAnnotation
{
    public bool Filled { get; set; }
    public double CornerRadius { get; set; }

    public override bool HitTest(PointD point, double tolerance) =>
        Filled ? Rect.Inflate(tolerance).Contains(point) : NearBorder(point, tolerance);
}

public sealed class EllipseAnnotation : BoxAnnotation
{
    public bool Filled { get; set; }

    public override bool HitTest(PointD point, double tolerance)
    {
        PointD c = Rect.Center;
        double rx = Rect.Width / 2, ry = Rect.Height / 2;
        if (rx < 0.5 || ry < 0.5) return Rect.Inflate(tolerance).Contains(point);

        // Normalised radial distance: 1.0 is exactly on the outline.
        double nx = (point.X - c.X) / rx, ny = (point.Y - c.Y) / ry;
        double radial = Math.Sqrt(nx * nx + ny * ny);
        if (Filled) return radial <= 1 + tolerance / Math.Min(rx, ry);
        double slack = (tolerance + StrokeWidth / 2) / Math.Min(rx, ry);
        return Math.Abs(radial - 1) <= slack;
    }
}

public sealed class HighlightAnnotation : BoxAnnotation
{
    public HighlightAnnotation() { Color = "#66FFEB3B"; }

    public override bool HitTest(PointD point, double tolerance) => Rect.Inflate(tolerance).Contains(point);
}

public sealed class BlurAnnotation : BoxAnnotation
{
    /// <summary>Edge length in pixels of each averaged block. Larger values hide more.</summary>
    public int BlockSize { get; set; } = 10;

    public override bool HitTest(PointD point, double tolerance) => Rect.Inflate(tolerance).Contains(point);
}

public sealed class PenAnnotation : Annotation
{
    public List<PointD> Points { get; set; } = new();

    [JsonIgnore]
    public override RectD Bounds
    {
        get
        {
            if (Points.Count == 0) return new RectD(0, 0, 0, 0);
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (PointD p in Points)
            {
                minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y);
                maxX = Math.Max(maxX, p.X); maxY = Math.Max(maxY, p.Y);
            }
            return new RectD(minX, minY, maxX - minX, maxY - minY).Inflate(StrokeWidth / 2);
        }
    }

    public override bool HitTest(PointD point, double tolerance)
    {
        double slack = tolerance + StrokeWidth / 2;
        if (Points.Count == 1) return Points[0].DistanceTo(point) <= slack;
        for (int i = 1; i < Points.Count; i++)
            if (Geometry2D.DistanceToSegment(point, Points[i - 1], Points[i]) <= slack) return true;
        return false;
    }

    public override void Translate(double dx, double dy)
    {
        for (int i = 0; i < Points.Count; i++)
            Points[i] = new PointD(Points[i].X + dx, Points[i].Y + dy);
    }
}

public sealed class TextAnnotation : Annotation
{
    public PointD Origin { get; set; }
    public string Text { get; set; } = "";
    public double FontSize { get; set; } = 24;
    public bool Bold { get; set; }

    /// <summary>Filled in by the renderer after measuring with real font metrics; not persisted.</summary>
    [JsonIgnore] public double MeasuredWidth { get; set; }
    [JsonIgnore] public double MeasuredHeight { get; set; }

    [JsonIgnore]
    public override RectD Bounds
    {
        get
        {
            if (MeasuredWidth > 0 && MeasuredHeight > 0)
                return new RectD(Origin.X, Origin.Y, MeasuredWidth, MeasuredHeight);

            // Rough estimate used before the first render (and in tests, where no font is available).
            string[] lines = Text.Split('\n');
            double widest = lines.Max(l => l.Length);
            return new RectD(Origin.X, Origin.Y, Math.Max(FontSize, widest * FontSize * 0.55), lines.Length * FontSize * 1.25);
        }
    }

    public override bool HitTest(PointD point, double tolerance) => Bounds.Inflate(tolerance).Contains(point);

    public override void Translate(double dx, double dy) => Origin = new PointD(Origin.X + dx, Origin.Y + dy);
}

public sealed class StepAnnotation : Annotation
{
    public PointD Center { get; set; }
    public int Number { get; set; } = 1;
    public double Radius { get; set; } = 16;

    [JsonIgnore]
    public override RectD Bounds => new(Center.X - Radius, Center.Y - Radius, Radius * 2, Radius * 2);

    public override bool HitTest(PointD point, double tolerance) => Center.DistanceTo(point) <= Radius + tolerance;

    public override void Translate(double dx, double dy) => Center = new PointD(Center.X + dx, Center.Y + dy);
}

using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ShotForge.Core.Documents;
using ShotForge.Core.Geometry;
using ShotForge.Core.Imaging;

namespace ShotForge.App.Rendering;

/// <summary>
/// Draws annotations with WPF primitives. The same code renders the live editor view and the flattened export,
/// so what you see while editing is exactly what ends up in the saved PNG.
/// </summary>
internal sealed class AnnotationRenderer
{
    private static readonly Typeface TextFace = new("Segoe UI");
    private static readonly Typeface TextFaceBold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    // Pixelated tiles are expensive to recompute while the user drags; cache by (annotation, rect, block size).
    private readonly Dictionary<(Guid Id, RectD Rect, int Block), BitmapSource> _blurCache = new();
    private PixelBuffer? _blurCacheBase;

    public void Draw(DrawingContext dc, PixelBuffer baseImage, IEnumerable<Annotation> annotations, Annotation? skip = null)
    {
        if (!ReferenceEquals(_blurCacheBase, baseImage))
        {
            _blurCache.Clear();
            _blurCacheBase = baseImage;
        }

        foreach (Annotation annotation in annotations)
        {
            if (ReferenceEquals(annotation, skip)) continue;
            DrawOne(dc, baseImage, annotation);
        }
    }

    private void DrawOne(DrawingContext dc, PixelBuffer baseImage, Annotation annotation)
    {
        switch (annotation)
        {
            case ArrowAnnotation arrow: DrawArrow(dc, arrow); break;
            case LineAnnotation line: dc.DrawLine(StrokePen(line), ToPoint(line.Start), ToPoint(line.End)); break;
            case RectAnnotation rect:
                dc.DrawRoundedRectangle(rect.Filled ? BrushOf(rect.Color) : null, StrokePen(rect),
                    ToRect(rect.Rect), rect.CornerRadius, rect.CornerRadius);
                break;
            case EllipseAnnotation ellipse:
                dc.DrawEllipse(ellipse.Filled ? BrushOf(ellipse.Color) : null, StrokePen(ellipse),
                    ToPoint(ellipse.Rect.Center), ellipse.Rect.Width / 2, ellipse.Rect.Height / 2);
                break;
            case HighlightAnnotation highlight:
            {
                Color color = ColorOf(highlight.Color);
                color.A = 0x66; // marker-style translucency regardless of the picked swatch
                dc.DrawRectangle(Frozen(new SolidColorBrush(color)), null, ToRect(highlight.Rect));
                break;
            }
            case BlurAnnotation blur: DrawBlur(dc, baseImage, blur); break;
            case PenAnnotation pen: DrawPen(dc, pen); break;
            case TextAnnotation text: DrawText(dc, text); break;
            case StepAnnotation step: DrawStep(dc, step); break;
        }
    }

    private static void DrawArrow(DrawingContext dc, ArrowAnnotation arrow)
    {
        PointD start = arrow.Start, end = arrow.End;
        double dx = end.X - start.X, dy = end.Y - start.Y;
        double length = Math.Sqrt(dx * dx + dy * dy);
        Pen pen = StrokePen(arrow);

        if (length < 1)
        {
            dc.DrawEllipse(BrushOf(arrow.Color), null, ToPoint(start), arrow.StrokeWidth / 2, arrow.StrokeWidth / 2);
            return;
        }

        double ux = dx / length, uy = dy / length;
        // A short arrow keeps its proportions instead of being all head.
        double headLength = Math.Min(ArrowAnnotation.HeadLength(arrow.StrokeWidth), length * 0.7);
        double halfWidth = headLength * 0.45;

        var baseCenter = new Point(end.X - ux * headLength, end.Y - uy * headLength);
        var left = new Point(baseCenter.X - uy * halfWidth, baseCenter.Y + ux * halfWidth);
        var right = new Point(baseCenter.X + uy * halfWidth, baseCenter.Y - ux * halfWidth);

        // The shaft stops inside the head so a thick, round-capped line does not poke out past the tip.
        var shaftEnd = new Point(end.X - ux * headLength * 0.6, end.Y - uy * headLength * 0.6);
        dc.DrawLine(pen, ToPoint(start), shaftEnd);

        var head = new StreamGeometry();
        using (StreamGeometryContext ctx = head.Open())
        {
            ctx.BeginFigure(ToPoint(end), isFilled: true, isClosed: true);
            ctx.LineTo(left, true, false);
            ctx.LineTo(right, true, false);
        }
        head.Freeze();
        dc.DrawGeometry(BrushOf(arrow.Color), new Pen(BrushOf(arrow.Color), 1) { LineJoin = PenLineJoin.Round }, head);
    }

    private void DrawBlur(DrawingContext dc, PixelBuffer baseImage, BlurAnnotation blur)
    {
        RectD? clamped = blur.Rect.Intersect(new RectD(0, 0, baseImage.Width, baseImage.Height));
        if (clamped is null || clamped.Value.Width < 1 || clamped.Value.Height < 1) return;

        RectD r = clamped.Value;
        int x = (int)Math.Floor(r.X), y = (int)Math.Floor(r.Y);
        int w = Math.Max(1, (int)Math.Ceiling(r.Right) - x), h = Math.Max(1, (int)Math.Ceiling(r.Bottom) - y);
        var key = (blur.Id, new RectD(x, y, w, h), blur.BlockSize);

        if (!_blurCache.TryGetValue(key, out BitmapSource? tile))
        {
            if (_blurCache.Count > 64) _blurCache.Clear();
            tile = baseImage.PixelateRegion(x, y, w, h, Math.Max(2, blur.BlockSize)).ToBitmapSource();
            _blurCache[key] = tile;
        }

        // Nearest-neighbor keeps the blocks crisp instead of smearing them into a soft blur.
        var group = new DrawingGroup();
        RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.NearestNeighbor);
        using (DrawingContext gdc = group.Open())
            gdc.DrawImage(tile, new Rect(x, y, w, h));
        dc.DrawDrawing(group);
    }

    private static void DrawPen(DrawingContext dc, PenAnnotation annotation)
    {
        IReadOnlyList<PointD> points = annotation.Points;
        Pen pen = StrokePen(annotation);
        pen.StartLineCap = pen.EndLineCap = PenLineCap.Round;
        pen.LineJoin = PenLineJoin.Round;

        if (points.Count == 0) return;
        if (points.Count == 1)
        {
            dc.DrawEllipse(BrushOf(annotation.Color), null, ToPoint(points[0]), annotation.StrokeWidth / 2, annotation.StrokeWidth / 2);
            return;
        }
        if (points.Count == 2)
        {
            dc.DrawLine(pen, ToPoint(points[0]), ToPoint(points[1]));
            return;
        }

        // Quadratic curves through segment midpoints turn the simplified polyline into a smooth stroke.
        var geometry = new StreamGeometry();
        using (StreamGeometryContext ctx = geometry.Open())
        {
            ctx.BeginFigure(ToPoint(points[0]), isFilled: false, isClosed: false);
            for (int i = 1; i < points.Count - 1; i++)
            {
                var mid = new Point((points[i].X + points[i + 1].X) / 2, (points[i].Y + points[i + 1].Y) / 2);
                ctx.QuadraticBezierTo(ToPoint(points[i]), mid, isStroked: true, isSmoothJoin: true);
            }
            ctx.LineTo(ToPoint(points[^1]), isStroked: true, isSmoothJoin: true);
        }
        geometry.Freeze();
        dc.DrawGeometry(null, pen, geometry);
    }

    private static void DrawText(DrawingContext dc, TextAnnotation annotation)
    {
        FormattedText formatted = Format(annotation.Text.Length == 0 ? " " : annotation.Text, annotation.FontSize,
            annotation.Bold, BrushOf(annotation.Color));
        annotation.MeasuredWidth = Math.Max(formatted.WidthIncludingTrailingWhitespace, annotation.FontSize * 0.6);
        annotation.MeasuredHeight = formatted.Height;
        dc.DrawText(formatted, ToPoint(annotation.Origin));
    }

    private static void DrawStep(DrawingContext dc, StepAnnotation step)
    {
        Point center = ToPoint(step.Center);
        dc.DrawEllipse(BrushOf(step.Color), new Pen(Brushes.White, Math.Max(1.5, step.Radius / 10)), center, step.Radius, step.Radius);

        FormattedText label = Format(step.Number.ToString(CultureInfo.InvariantCulture), step.Radius * 1.15, bold: true, Brushes.White);
        dc.DrawText(label, new Point(center.X - label.Width / 2, center.Y - label.Height / 2));
    }

    public static FormattedText Format(string text, double fontSize, bool bold, Brush brush) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, bold ? TextFaceBold : TextFace, fontSize, brush, 1.0);

    private static Pen StrokePen(Annotation annotation)
    {
        var pen = new Pen(BrushOf(annotation.Color), annotation.StrokeWidth)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };
        pen.Freeze();
        return pen;
    }

    private static readonly Dictionary<string, SolidColorBrush> BrushCache = new();

    private static SolidColorBrush BrushOf(string color)
    {
        if (BrushCache.TryGetValue(color, out SolidColorBrush? cached)) return cached;
        SolidColorBrush brush = Frozen(new SolidColorBrush(ColorOf(color)));
        BrushCache[color] = brush;
        return brush;
    }

    private static SolidColorBrush Frozen(SolidColorBrush brush) { brush.Freeze(); return brush; }

    public static Color ColorOf(string text)
    {
        try { return (Color)ColorConverter.ConvertFromString(text); }
        catch (FormatException) { return Colors.Red; } // a hand-edited settings file must not crash rendering
    }

    private static Point ToPoint(PointD p) => new(p.X, p.Y);
    private static Rect ToRect(RectD r) => new(r.X, r.Y, Math.Max(0, r.Width), Math.Max(0, r.Height));
}

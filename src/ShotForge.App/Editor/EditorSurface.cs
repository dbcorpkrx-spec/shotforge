using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ShotForge.App.Rendering;
using ShotForge.Core.Documents;
using ShotForge.Core.Geometry;
using ShotForge.Core.Imaging;

namespace ShotForge.App.Editor;

public enum EditorTool { Select, Arrow, Line, Rectangle, Ellipse, Pen, Highlight, Blur, Text, Step, Crop }

/// <summary>
/// The canvas of the editor: draws the image and its annotations and turns mouse input into edits.
/// All coordinates are image pixels; the parent scales the whole surface to zoom, so nothing here depends on zoom
/// except sizes that should stay constant on screen (handles, hit tolerance).
/// </summary>
public sealed class EditorSurface : FrameworkElement
{
    private enum Drag { None, Create, Move, Resize, Crop }

    private static readonly Brush HandleFill = Freeze(new SolidColorBrush(Colors.White));
    private static readonly Brush AccentBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x4C, 0x8D, 0xFF)));
    private static readonly Brush CropDim = Freeze(new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)));

    private readonly AnnotationRenderer _renderer = new();
    private EditorDocument _document = new(new PixelBuffer(1, 1));
    private DocumentHistory _history;
    private PixelBuffer? _bitmapFor;
    private BitmapSource? _bitmap;

    private Drag _drag = Drag.None;
    private PointD _dragStart;
    private PointD _lastPoint;
    private int _resizeHandle = -1;
    private bool _changedDuringDrag;
    private Annotation? _creating;

    public EditorSurface()
    {
        _history = new DocumentHistory(_document);
        Focusable = true;
        ClipToBounds = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
    }

    public EditorTool Tool { get; set; } = EditorTool.Arrow;
    public string CurrentColor { get; set; } = "#FFE53935";
    public double CurrentStroke { get; set; } = 4;

    /// <summary>Current zoom factor, set by the window. Used to keep handles and hit areas a constant size on screen.</summary>
    public double Zoom { get; set; } = 1;

    public EditorDocument Document => _document;
    public Annotation? Selected { get; private set; }
    public RectD? PendingCrop { get; private set; }

    /// <summary>Annotation being edited through the in-place text box; it is not drawn so it does not double up.</summary>
    public TextAnnotation? EditingText { get; set; }

    public bool CanUndo => _history.CanUndo;
    public bool CanRedo => _history.CanRedo;

    public event Action? DocumentChanged;
    public event Action? SelectionChanged;
    public event Action<TextAnnotation>? TextEditRequested;
    public event Action<PointD>? PointerMoved;

    public void SetDocument(EditorDocument document)
    {
        _document = document;
        _history = new DocumentHistory(document);
        Selected = null;
        PendingCrop = null;
        InvalidateMeasure();
        InvalidateVisual();
        DocumentChanged?.Invoke();
    }

    // ---------------------------------------------------------------- layout & drawing

    protected override Size MeasureOverride(Size availableSize) => new(_document.Base.Width, _document.Base.Height);

    protected override void OnRender(DrawingContext dc)
    {
        PixelBuffer baseImage = _document.Base;
        if (!ReferenceEquals(_bitmapFor, baseImage))
        {
            _bitmap = baseImage.ToBitmapSource();
            _bitmapFor = baseImage;
        }

        dc.DrawImage(_bitmap!, new Rect(0, 0, baseImage.Width, baseImage.Height));
        _renderer.Draw(dc, baseImage, _document.Annotations, skip: EditingText);

        if (Selected is not null && !ReferenceEquals(Selected, EditingText)) DrawSelection(dc, Selected);
        if (Tool == EditorTool.Crop || PendingCrop is not null) DrawCropOverlay(dc);
    }

    private void DrawSelection(DrawingContext dc, Annotation annotation)
    {
        double px = 1 / Math.Max(Zoom, 0.01); // one screen pixel in image units
        RectD b = annotation.Bounds.Inflate(2 * px);

        var dashed = new Pen(AccentBrush, px) { DashStyle = new DashStyle(new double[] { 4, 3 }, 0) };
        dc.DrawRectangle(null, dashed, new Rect(b.X, b.Y, b.Width, b.Height));

        double size = 8 * px;
        var handlePen = new Pen(AccentBrush, px);
        foreach (PointD h in annotation.Handles)
            dc.DrawRectangle(HandleFill, handlePen, new Rect(h.X - size / 2, h.Y - size / 2, size, size));
    }

    private void DrawCropOverlay(DrawingContext dc)
    {
        if (PendingCrop is not { } crop) return;
        double w = _document.Base.Width, h = _document.Base.Height;
        double px = 1 / Math.Max(Zoom, 0.01);

        // Dim everything outside the kept region with four bars, so the inside stays at full brightness.
        dc.DrawRectangle(CropDim, null, new Rect(0, 0, w, crop.Y));
        dc.DrawRectangle(CropDim, null, new Rect(0, crop.Bottom, w, Math.Max(0, h - crop.Bottom)));
        dc.DrawRectangle(CropDim, null, new Rect(0, crop.Y, crop.X, crop.Height));
        dc.DrawRectangle(CropDim, null, new Rect(crop.Right, crop.Y, Math.Max(0, w - crop.Right), crop.Height));
        dc.DrawRectangle(null, new Pen(Brushes.White, 1.5 * px) { DashStyle = DashStyles.Dash }, new Rect(crop.X, crop.Y, crop.Width, crop.Height));
    }

    // ---------------------------------------------------------------- selection API

    public void Select(Annotation? annotation)
    {
        if (ReferenceEquals(Selected, annotation)) return;
        Selected = annotation;
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    public void DeleteSelected()
    {
        if (Selected is null) return;
        _document.Annotations.Remove(Selected);
        Selected = null;
        Commit();
        SelectionChanged?.Invoke();
    }

    public void DuplicateSelected()
    {
        if (Selected is null) return;
        Annotation copy = Selected.Clone();
        copy.Id = Guid.NewGuid();
        copy.Translate(18, 18);
        _document.Annotations.Add(copy);
        Selected = copy;
        Commit();
        SelectionChanged?.Invoke();
    }

    public void ApplyPropertiesToSelected(Action<Annotation> mutate, bool commit = true)
    {
        if (Selected is null) return;
        mutate(Selected);
        if (commit) Commit(); else InvalidateVisual();
    }

    /// <summary>Applies new color/stroke to the selected annotation as one undoable change.</summary>
    /// <param name="commit">Pass false while a slider is being dragged and call <see cref="Commit"/> once on release,
    /// so one drag produces one undo step instead of dozens.</param>
    public void ApplyStyleToSelected(string? color, double? stroke, bool commit = true)
    {
        if (Selected is null) return;
        if (color is not null) Selected.Color = color;
        if (stroke is double s)
        {
            Selected.StrokeWidth = s;
            if (Selected is TextAnnotation text) text.FontSize = TextSizeFor(s);
            if (Selected is StepAnnotation step) step.Radius = StepRadiusFor(s);
        }
        if (commit) Commit(); else InvalidateVisual();
    }

    public static double TextSizeFor(double stroke) => 12 + stroke * 3;
    public static double StepRadiusFor(double stroke) => Math.Max(12, stroke * 4);

    /// <summary>Records the current state as an undo step and redraws. Call after any completed edit.</summary>
    public void Commit()
    {
        _history.Commit(_document);
        InvalidateVisual();
        DocumentChanged?.Invoke();
    }

    public void Undo() { if (_history.Undo(_document)) AfterHistoryMove(); }
    public void Redo() { if (_history.Redo(_document)) AfterHistoryMove(); }

    private void AfterHistoryMove()
    {
        if (Selected is not null && !_document.Annotations.Any(a => a.Id == Selected.Id)) Selected = null;
        else if (Selected is not null) Selected = _document.Annotations.First(a => a.Id == Selected.Id);
        PendingCrop = null;
        InvalidateMeasure();
        InvalidateVisual();
        SelectionChanged?.Invoke();
        DocumentChanged?.Invoke();
    }

    public void ApplyCrop()
    {
        if (PendingCrop is not { } crop || crop.Width < 2 || crop.Height < 2) return;
        _document.Crop(crop);
        PendingCrop = null;
        Selected = null;
        InvalidateMeasure();
        Commit();
        SelectionChanged?.Invoke();
    }

    public void CancelCrop()
    {
        PendingCrop = null;
        InvalidateVisual();
    }

    /// <summary>Renders the image with every annotation baked in (no selection handles, no crop overlay).</summary>
    public PixelBuffer Flatten()
    {
        PixelBuffer baseImage = _document.Base;
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawImage(baseImage.ToBitmapSource(), new Rect(0, 0, baseImage.Width, baseImage.Height));
            _renderer.Draw(dc, baseImage, _document.Annotations);
        }
        var target = new RenderTargetBitmap(baseImage.Width, baseImage.Height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        return PixelBuffer.FromBitmapSource(target);
    }

    // ---------------------------------------------------------------- mouse

    private PointD ImagePoint(MouseEventArgs e)
    {
        Point p = e.GetPosition(this);
        return new PointD(p.X, p.Y);
    }

    private double HitTolerance => 6 / Math.Max(Zoom, 0.01);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        PointD p = ImagePoint(e);
        _dragStart = _lastPoint = p;
        _changedDuringDrag = false;

        switch (Tool)
        {
            case EditorTool.Select: BeginSelectDrag(p, e.ClickCount); break;
            case EditorTool.Arrow: BeginCreate(new ArrowAnnotation { Start = p, End = p }); break;
            case EditorTool.Line: BeginCreate(new LineAnnotation { Start = p, End = p }); break;
            case EditorTool.Rectangle: BeginCreate(new RectAnnotation { Rect = new RectD(p.X, p.Y, 0, 0) }); break;
            case EditorTool.Ellipse: BeginCreate(new EllipseAnnotation { Rect = new RectD(p.X, p.Y, 0, 0) }); break;
            case EditorTool.Highlight: BeginCreate(new HighlightAnnotation { Rect = new RectD(p.X, p.Y, 0, 0) }); break;
            case EditorTool.Blur: BeginCreate(new BlurAnnotation { Rect = new RectD(p.X, p.Y, 0, 0) }); break;
            case EditorTool.Pen: BeginCreate(new PenAnnotation { Points = { p } }); break;
            case EditorTool.Text: PlaceText(p); return;
            case EditorTool.Step: PlaceStep(p); return;
            case EditorTool.Crop:
                _drag = Drag.Crop;
                PendingCrop = null;
                break;
        }
        if (_drag != Drag.None) CaptureMouse();
    }

    private void BeginSelectDrag(PointD p, int clickCount)
    {
        if (Selected is not null)
        {
            int handle = HitHandle(Selected, p);
            if (handle >= 0)
            {
                _drag = Drag.Resize;
                _resizeHandle = handle;
                Selected.BeginResize(handle);
                return;
            }
        }

        Annotation? hit = _document.Annotations.LastOrDefault(a => a.HitTest(p, HitTolerance));
        Select(hit);
        if (hit is null) return;

        if (clickCount >= 2 && hit is TextAnnotation text)
        {
            TextEditRequested?.Invoke(text);
            return;
        }
        _drag = Drag.Move;
    }

    private int HitHandle(Annotation annotation, PointD p)
    {
        double radius = 7 / Math.Max(Zoom, 0.01);
        IReadOnlyList<PointD> handles = annotation.Handles;
        for (int i = 0; i < handles.Count; i++)
            if (handles[i].DistanceTo(p) <= radius) return i;
        return -1;
    }

    private void BeginCreate(Annotation annotation)
    {
        annotation.Color = CurrentColor;
        annotation.StrokeWidth = CurrentStroke;

        _creating = annotation;
        _document.Annotations.Add(annotation);
        Select(annotation);
        _drag = Drag.Create;
    }

    private void PlaceText(PointD p)
    {
        var text = new TextAnnotation
        {
            Origin = p,
            Text = "",
            Color = CurrentColor,
            StrokeWidth = CurrentStroke,
            FontSize = TextSizeFor(CurrentStroke),
        };
        _document.Annotations.Add(text);
        Select(text);
        TextEditRequested?.Invoke(text);
    }

    private void PlaceStep(PointD p)
    {
        var step = new StepAnnotation
        {
            Center = p,
            Number = _document.NextStepNumber(),
            Color = CurrentColor,
            StrokeWidth = CurrentStroke,
            Radius = StepRadiusFor(CurrentStroke),
        };
        _document.Annotations.Add(step);
        Select(step);
        Commit();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        PointD p = ImagePoint(e);
        PointerMoved?.Invoke(p);

        if (_drag == Drag.None || e.LeftButton != MouseButtonState.Pressed) return;

        switch (_drag)
        {
            case Drag.Create: UpdateCreate(p, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); break;
            case Drag.Move when Selected is not null:
                Selected.Translate(p.X - _lastPoint.X, p.Y - _lastPoint.Y);
                _changedDuringDrag = true;
                break;
            case Drag.Resize when Selected is not null:
                Selected.MoveHandle(_resizeHandle, p);
                _changedDuringDrag = true;
                break;
            case Drag.Crop:
                PendingCrop = ClampToImage(RectD.FromPoints(_dragStart, p));
                break;
        }
        _lastPoint = p;
        InvalidateVisual();
    }

    private void UpdateCreate(PointD p, bool constrain)
    {
        switch (_creating)
        {
            case TwoPointAnnotation line:
                line.End = constrain ? SnapAngle(line.Start, p) : p;
                break;
            case BoxAnnotation box:
            {
                PointD end = p;
                if (constrain) // Shift draws a square/circle
                {
                    double side = Math.Max(Math.Abs(p.X - _dragStart.X), Math.Abs(p.Y - _dragStart.Y));
                    end = new PointD(_dragStart.X + Math.Sign(p.X - _dragStart.X) * side, _dragStart.Y + Math.Sign(p.Y - _dragStart.Y) * side);
                }
                box.Rect = RectD.FromPoints(_dragStart, end);
                break;
            }
            case PenAnnotation pen:
                if (pen.Points[^1].DistanceTo(p) >= 1.5) pen.Points.Add(p);
                break;
        }
    }

    /// <summary>Rounds the direction of a line to the nearest 45 degrees (hold Shift while drawing).</summary>
    private static PointD SnapAngle(PointD from, PointD to)
    {
        double dx = to.X - from.X, dy = to.Y - from.Y;
        double length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 1) return to;
        double angle = Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4)) * (Math.PI / 4);
        return new PointD(from.X + Math.Cos(angle) * length, from.Y + Math.Sin(angle) * length);
    }

    private RectD ClampToImage(RectD r) =>
        r.Intersect(new RectD(0, 0, _document.Base.Width, _document.Base.Height)) ?? new RectD(0, 0, 0, 0);

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_drag == Drag.None) return;
        ReleaseMouseCapture();

        Drag finished = _drag;
        _drag = Drag.None;

        switch (finished)
        {
            case Drag.Create: FinishCreate(); break;
            case Drag.Move or Drag.Resize:
                if (_changedDuringDrag) Commit();
                break;
            case Drag.Crop:
                if (PendingCrop is { Width: < 4 } or { Height: < 4 }) PendingCrop = null;
                InvalidateVisual();
                break;
        }
        _creating = null;
    }

    private void FinishCreate()
    {
        Annotation? created = _creating;
        if (created is null) return;

        bool tiny = created switch
        {
            TwoPointAnnotation l => l.Start.DistanceTo(l.End) < 3,
            BoxAnnotation b => b.Rect.Width < 3 || b.Rect.Height < 3,
            PenAnnotation p => p.Points.Count < 2,
            _ => false,
        };

        if (tiny && created is not PenAnnotation)
        {
            _document.Annotations.Remove(created);
            Select(null);
            InvalidateVisual();
            return;
        }

        if (created is PenAnnotation pen)
        {
            // A single click makes a dot; a drag is smoothed by dropping points that do not change the shape.
            if (pen.Points.Count > 2) pen.Points = Geometry2D.Simplify(pen.Points, 0.8);
        }
        Commit();
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        // Right click always means "pick up what is under the cursor", whatever tool is active.
        Annotation? hit = _document.Annotations.LastOrDefault(a => a.HitTest(ImagePoint(e), HitTolerance));
        Select(hit);
    }

    public void BeginEditExistingText() { if (Selected is TextAnnotation t) TextEditRequested?.Invoke(t); }

    /// <summary>Called by the window when the in-place text box is committed or cancelled.</summary>
    public void FinishText(TextAnnotation text, string? newText)
    {
        EditingText = null;
        if (newText is null || string.IsNullOrWhiteSpace(newText))
        {
            _document.Annotations.Remove(text);
            if (ReferenceEquals(Selected, text)) Selected = null;
        }
        else
        {
            text.Text = newText;
        }
        Commit();
        SelectionChanged?.Invoke();
    }

    private static T Freeze<T>(T freezable) where T : Freezable { freezable.Freeze(); return freezable; }
}

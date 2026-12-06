using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ShotForge.Core.Capture;
using ShotForge.Core.Geometry;
using ShotForge.Core.Imaging;

namespace ShotForge.App.Capture;

/// <summary>
/// Full-screen overlay for picking what to capture. It shows a frozen screenshot of the desktop (so menus and
/// tooltips that would vanish on a click are still there), dims it, and lets the user drag a region or click a window.
/// Selection coordinates are physical screen pixels.
/// </summary>
internal sealed class RegionSelectorWindow : Window
{
    private const uint SWP_SHOWWINDOW = 0x0040;
    private static readonly IntPtr HwndTopmost = new(-1);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    private readonly PixelBuffer _frozen;
    private readonly BitmapSource _frozenBitmap;
    private readonly RectI _screen;
    private readonly bool _windowOnly;
    private readonly IReadOnlyList<RectI> _windows;
    private readonly string _hint;

    private readonly PaintSurface _surface;
    private bool _pressed;
    private bool _dragging;
    private Point _pressDip;
    private RectI? _selection;
    private RectI? _hoverWindow;
    private Point _mouseDip;

    private RegionSelectorWindow(PixelBuffer frozen, RectI screen, bool windowOnly, IReadOnlyList<RectI> windows, string? hint)
    {
        _frozen = frozen;
        _frozenBitmap = frozen.ToBitmapSource();
        _screen = screen;
        _windowOnly = windowOnly;
        _windows = windows;
        _hint = hint ?? (windowOnly ? "Clique na janela · Esc cancela" : "Arraste para selecionar · clique numa janela · Esc cancela");

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        Cursor = Cursors.Cross;
        WindowStartupLocation = WindowStartupLocation.Manual;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        // The window's own chrome (a Border with the Background brush) paints over anything drawn in the window's
        // OnRender, so the overlay is drawn by a child element that fills the window instead.
        _surface = new PaintSurface(Paint);
        Content = _surface;

        SourceInitialized += (_, _) =>
        {
            // WPF positions windows in device-independent units, which breaks across monitors with different DPI.
            // Placing the window in raw pixels guarantees it covers the virtual screen exactly.
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            SetWindowPos(hwnd, HwndTopmost, screen.X, screen.Y, screen.Width, screen.Height, SWP_SHOWWINDOW);
        };
        Loaded += (_, _) => { Activate(); Focus(); };
    }

    public RectI? Selection { get; private set; }

    /// <summary>Shows the overlay and returns the chosen screen rectangle, or null if the user cancelled.</summary>
    public static RectI? Pick(PixelBuffer frozen, RectI screen, bool windowOnly, string? hint = null)
    {
        // Snapshot before the overlay exists, so it cannot appear in its own window list.
        IReadOnlyList<RectI> windows = WindowFinder.Snapshot();
        var overlay = new RegionSelectorWindow(frozen, screen, windowOnly, windows, hint);
        overlay.ShowDialog();
        return overlay.Selection;
    }

    // ------------------------------------------------------------------ coordinates

    private double Scale => VisualTreeHelper.GetDpi(this).DpiScaleX;

    private (int X, int Y) ToScreenPixel(Point dip) =>
        (_screen.X + (int)Math.Floor(dip.X * Scale), _screen.Y + (int)Math.Floor(dip.Y * Scale));

    private Rect ToDip(RectI screenRect)
    {
        double s = Scale;
        return new Rect((screenRect.X - _screen.X) / s, (screenRect.Y - _screen.Y) / s, screenRect.Width / s, screenRect.Height / s);
    }

    // ------------------------------------------------------------------ input

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape) Close();
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        Close();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        _mouseDip = e.GetPosition(this);

        if (_pressed && !_windowOnly)
        {
            Vector moved = _mouseDip - _pressDip;
            if (!_dragging && (Math.Abs(moved.X) > 4 || Math.Abs(moved.Y) > 4)) _dragging = true;
            if (_dragging) _selection = ClampToScreen(RectFromDips(_pressDip, _mouseDip));
        }
        else if (!_pressed)
        {
            var (x, y) = ToScreenPixel(_mouseDip);
            _hoverWindow = WindowFinder.FromPoint(_windows, x, y);
        }
        _surface.InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _pressed = true;
        _dragging = false;
        _pressDip = e.GetPosition(this);
        CaptureMouse();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_pressed) return;
        _pressed = false;
        ReleaseMouseCapture();

        RectI? chosen = _dragging ? _selection : _hoverWindow;
        if (chosen is { Width: >= 2, Height: >= 2 } rect)
        {
            Selection = ClampToScreen(rect);
            Close();
            return;
        }
        _selection = null;
        _dragging = false;
        _surface.InvalidateVisual();
    }

    private RectI RectFromDips(Point a, Point b)
    {
        var (x0, y0) = ToScreenPixel(a);
        var (x1, y1) = ToScreenPixel(b);
        return new RectI(Math.Min(x0, x1), Math.Min(y0, y1), Math.Abs(x1 - x0) + 1, Math.Abs(y1 - y0) + 1);
    }

    private RectI ClampToScreen(RectI r) => r.Intersect(_screen) ?? new RectI(r.X, r.Y, 0, 0);

    // ------------------------------------------------------------------ drawing

    private void Paint(DrawingContext dc)
    {
        double s = Scale;
        var full = new Rect(0, 0, _frozen.Width / s, _frozen.Height / s);

        dc.DrawImage(_frozenBitmap, full);
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), null, full);

        // While nothing is being dragged, preview the window under the cursor as if it were the selection.
        RectI? highlight = _dragging ? _selection : _hoverWindow;
        if (highlight is not { } area) { DrawHint(dc); return; }

        Rect hole = ToDip(area);
        dc.PushClip(new RectangleGeometry(hole));
        dc.DrawImage(_frozenBitmap, full); // the selected area shows the original, undimmed
        dc.Pop();

        var accent = new SolidColorBrush(Color.FromRgb(0x4C, 0x8D, 0xFF));
        dc.DrawRectangle(null, new Pen(accent, 2), hole);

        DrawLabel(dc, $"{area.Width} × {area.Height}", new Point(hole.X, hole.Y - 4), above: true);
    }

    private void DrawHint(DrawingContext dc) =>
        DrawLabel(dc, _hint, new Point(_mouseDip.X + 18, _mouseDip.Y + 22), above: false);

    private void DrawLabel(DrawingContext dc, string text, Point anchor, bool above)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 13, Brushes.White, Scale);

        double w = formatted.Width + 14, h = formatted.Height + 8;
        double x = Math.Max(2, Math.Min(anchor.X, _surface.ActualWidth - w - 2));
        double y = above ? anchor.Y - h : anchor.Y;
        if (y < 2) y = anchor.Y + 8 + 2; // not enough room above the selection: put the label inside its top edge

        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE0, 0x1E, 0x1F, 0x22)), null, new Rect(x, y, w, h), 4, 4);
        dc.DrawText(formatted, new Point(x + 7, y + 4));
    }

    /// <summary>Plain element whose rendering is delegated to the owning window.</summary>
    private sealed class PaintSurface : FrameworkElement
    {
        private readonly Action<DrawingContext> _paint;
        public PaintSurface(Action<DrawingContext> paint) => _paint = paint;
        protected override void OnRender(DrawingContext drawingContext) => _paint(drawingContext);
    }
}

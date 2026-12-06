using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ShotForge.App.Services;
using ShotForge.Core.Imaging;

namespace ShotForge.App.Capture;

/// <summary>
/// A borderless, always-on-top floating reference window for any capture or edited image.
/// Drag to move, mouse wheel to resize, Shift+wheel to change opacity, double-click to edit.
/// </summary>
public partial class PinnedImageWindow : Window
{
    private readonly PixelBuffer _image;
    private readonly Action<PixelBuffer>? _openInEditor;
    private double _scale = 1.0;
    private double _baseDipWidth;
    private double _baseDipHeight;

    public PinnedImageWindow(PixelBuffer image, Action<PixelBuffer>? openInEditor = null)
    {
        InitializeComponent();
        _image = image;
        _openInEditor = openInEditor;

        Preview.Source = image.ToBitmapSource();

        Loaded += (_, _) =>
        {
            double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            _baseDipWidth = image.Width / dpi;
            _baseDipHeight = image.Height / dpi;

            Rect work = SystemParameters.WorkArea;
            double maxW = work.Width * 0.65;
            double maxH = work.Height * 0.65;
            if (_baseDipWidth > maxW || _baseDipHeight > maxH)
                _scale = Math.Min(maxW / _baseDipWidth, maxH / _baseDipHeight);

            ApplyScale();
            Left = Math.Max(work.Left, work.Right - (Preview.Width + 34) - 24);
            Top = Math.Max(work.Top, work.Top + 24);
        };
    }

    private void ApplyScale()
    {
        Preview.Width = Math.Max(64, _baseDipWidth * _scale);
        Preview.Height = Math.Max(48, _baseDipHeight * _scale);
        HudInfo.Text = $"{_image.Width}×{_image.Height} · {_scale:P0} · {Opacity:P0}";
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_openInEditor is null) return;
        _openInEditor(_image);
        Close();
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            Opacity = Math.Clamp(Opacity + (e.Delta > 0 ? 0.08 : -0.08), 0.25, 1.0);
        }
        else
        {
            _scale = Math.Clamp(_scale * (e.Delta > 0 ? 1.08 : 1 / 1.08), 0.2, 4.0);
        }
        ApplyScale();
        e.Handled = true;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }

    private void OnMouseEnter(object sender, MouseEventArgs e)
    {
        Hud.IsHitTestVisible = true;
        Hud.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(140)));
        Frame.BorderBrush = (Brush)FindResource("Accent");
    }

    private void OnMouseLeave(object sender, MouseEventArgs e)
    {
        Hud.IsHitTestVisible = false;
        Hud.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(180)));
        Frame.BorderBrush = (Brush)FindResource("PanelBorder");
    }

    private void OnCopy(object sender, RoutedEventArgs e) => ClipboardHelper.TrySetImage(_image.ToBitmapSource());

    private void OnEdit(object sender, RoutedEventArgs e)
    {
        _openInEditor?.Invoke(_image);
        Close();
    }

    private void OnSetOpacity(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string s } && double.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, out double v))
        {
            Opacity = v;
            ApplyScale();
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}

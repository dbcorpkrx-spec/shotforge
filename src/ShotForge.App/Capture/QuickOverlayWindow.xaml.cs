using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using ShotForge.App.Services;
using ShotForge.Core.Imaging;

namespace ShotForge.App.Capture;

/// <summary>
/// Non-intrusive post-capture card shown in the bottom-right corner of the screen with 1-click actions
/// (Copy, Edit, Pin) and file drag-and-drop, auto-dismissing after a few seconds of inactivity.
/// </summary>
public partial class QuickOverlayWindow : Window
{
    private readonly PixelBuffer _image;
    private readonly string _savedPath;
    private readonly Action _openEditor;
    private readonly Action _pinImage;
    private readonly DispatcherTimer _autoClose;

    private bool _pressed;
    private Point _pressPoint;

    public QuickOverlayWindow(PixelBuffer image, string savedPath, Action openEditor, Action pinImage, bool alreadyCopied)
    {
        InitializeComponent();
        _image = image;
        _savedPath = savedPath;
        _openEditor = openEditor;
        _pinImage = pinImage;

        Thumbnail.Source = image.ToBitmapSource();
        InfoText.Text = $"{image.Width} × {image.Height} px";
        if (alreadyCopied) CopyButton.Content = "Copiado ✓";

        _autoClose = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        _autoClose.Tick += (_, _) => { _autoClose.Stop(); Close(); };

        Loaded += (_, _) =>
        {
            Rect work = SystemParameters.WorkArea;
            Left = work.Right - ActualWidth - 6;
            Top = work.Bottom - ActualHeight - 6;
            _autoClose.Start();
        };
        Closed += (_, _) => _autoClose.Stop();
    }

    private void OnMouseEnter(object sender, MouseEventArgs e) => _autoClose.Stop();

    private void OnMouseLeave(object sender, MouseEventArgs e)
    {
        if (!_pressed) _autoClose.Start();
    }

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        _pressed = true;
        _pressPoint = e.GetPosition(PreviewCard);
    }

    private void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_pressed || e.LeftButton != MouseButtonState.Pressed) return;
        Vector delta = e.GetPosition(PreviewCard) - _pressPoint;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        _pressed = false;
        _autoClose.Stop();
        var data = new DataObject(DataFormats.FileDrop, new[] { _savedPath });
        DragDrop.DoDragDrop(PreviewCard, data, DragDropEffects.Copy);
        _autoClose.Start();
    }

    private void OnPreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_pressed) return;
        _pressed = false;
        OnEdit(sender, e);
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if (ClipboardHelper.TrySetImage(_image.ToBitmapSource()))
            CopyButton.Content = "Copiado ✓";
        else
            MessageBox.Show(this, ClipboardHelper.LastFailure ?? "A área de transferência está ocupada.",
                "ShotForge", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void OnEdit(object sender, RoutedEventArgs e)
    {
        Close();
        _openEditor();
    }

    private void OnPin(object sender, RoutedEventArgs e)
    {
        Close();
        _pinImage();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}

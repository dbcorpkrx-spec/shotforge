using System.Windows;
using System.Windows.Controls;
using ShotForge.App.Capture;
using ShotForge.App.Editor;
using ShotForge.Core.Documents;
using ShotForge.Core.Geometry;
using ShotForge.Core.Imaging;
using ShotForge.Core.Settings;

namespace ShotForge.Tests;

public class UiModernizationTests
{
    [Fact]
    public void DuplicateSelected_clones_and_offsets_the_selected_annotation()
    {
        WpfHost.Run(() =>
        {
            var surface = new EditorSurface();
            var rect = new RectAnnotation { Rect = new RectD(10, 20, 40, 30) };
            var doc = new EditorDocument(new PixelBuffer(200, 200));
            doc.Annotations.Add(rect);
            surface.SetDocument(doc);
            surface.Select(rect);

            surface.DuplicateSelected();

            Assert.Equal(2, doc.Annotations.Count);
            var copy = Assert.IsType<RectAnnotation>(surface.Selected);
            Assert.NotEqual(rect.Id, copy.Id);
            Assert.Equal(28, copy.Rect.X);
            Assert.Equal(38, copy.Rect.Y);
        });
    }

    [Fact]
    public void EditorWindow_shows_contextual_popover_controls_matching_the_selected_annotation()
    {
        WpfHost.Run(() =>
        {
            var doc = new EditorDocument(new PixelBuffer(300, 200));
            var rect = new RectAnnotation { Rect = new RectD(10, 10, 80, 50) };
            doc.Annotations.Add(rect);

            var window = new EditorWindow(doc, "sample.png", new AppSettings());
            window.Show();
            try
            {
                var contextControls = (FrameworkElement)window.FindName("ContextControls");
                var filledToggle = (FrameworkElement)window.FindName("FilledToggle");
                var roundedToggle = (FrameworkElement)window.FindName("RoundedToggle");
                var boldToggle = (FrameworkElement)window.FindName("BoldToggle");
                var surface = (EditorSurface)window.FindName("Surface");

                Assert.Equal(Visibility.Collapsed, contextControls.Visibility);

                surface.Select(rect);
                Assert.Equal(Visibility.Visible, contextControls.Visibility);
                Assert.Equal(Visibility.Visible, filledToggle.Visibility);
                Assert.Equal(Visibility.Visible, roundedToggle.Visibility);
                Assert.Equal(Visibility.Collapsed, boldToggle.Visibility);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void QuickOverlayWindow_and_PinnedImageWindow_open_and_close_cleanly()
    {
        WpfHost.Run(() =>
        {
            var img = new PixelBuffer(120, 80);

            var overlay = new QuickOverlayWindow(img, "capture.png", () => { }, () => { }, alreadyCopied: true);
            overlay.Show();
            Assert.Equal("Copiado ✓", ((Button)overlay.FindName("CopyButton")).Content);
            overlay.Close();

            var pin = new PinnedImageWindow(img);
            pin.Show();
            pin.Close();
        });
    }
}

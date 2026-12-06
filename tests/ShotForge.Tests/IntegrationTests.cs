using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ShotForge.App.Editor;
using ShotForge.Core.Capture;
using ShotForge.Core.Documents;
using ShotForge.Core.Geometry;
using ShotForge.Core.Imaging;
using ShotForge.Core.Ocr;

namespace ShotForge.Tests;

/// <summary>Tests that touch real Windows services (GDI, WPF rendering, the OCR engine). They need an interactive desktop session.</summary>
public class IntegrationTests
{
    [Fact]
    public void Screen_capture_returns_an_opaque_image_of_the_requested_size()
    {
        RectI screen = ScreenCapturer.VirtualScreen;
        Assert.True(screen.Width > 0 && screen.Height > 0);

        PixelBuffer shot = ScreenCapturer.Capture(screen.X, screen.Y, 200, 100);

        Assert.Equal(200, shot.Width);
        Assert.Equal(100, shot.Height);
        for (int i = 3; i < shot.Data.Length; i += 4)
            Assert.Equal(255, shot.Data[i]); // GDI leaves alpha undefined; the capturer must force it opaque

        Assert.Contains(shot.Data.Where((_, i) => i % 4 != 3), b => b != 0); // not an all-black failure
    }

    [Fact]
    public void Screen_capture_rejects_an_empty_area()
    {
        Assert.Throws<ArgumentException>(() => ScreenCapturer.Capture(0, 0, 0, 10));
    }

    [Fact]
    public void Monitor_under_the_cursor_lies_inside_the_virtual_screen()
    {
        RectI monitor = ScreenCapturer.MonitorFromCursor();
        RectI virtualScreen = ScreenCapturer.VirtualScreen;

        Assert.True(monitor.Width > 0 && monitor.Height > 0);
        Assert.Equal(monitor, monitor.Intersect(virtualScreen));
    }

    [Fact]
    public async Task Ocr_reads_text_drawn_into_an_image()
    {
        // No I, l, 1, O or 0: in a sans-serif face those glyphs are genuinely ambiguous ("Hello" came back as "Helio"),
        // which would make the test measure the font instead of the OCR plumbing.
        PixelBuffer image = StaRunner.Run(() => RenderText("SHOTFORGE CAPTURE 2468", 40));

        OcrResult result;
        try { result = await OcrService.RecognizeAsync(image); }
        catch (InvalidOperationException ex) when (ex.Message.Contains("pacote de OCR"))
        {
            return; // this Windows install has no OCR language pack; nothing meaningful to assert
        }

        Assert.Contains("SHOTFORGE", result.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CAPTURE", result.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("2468", result.Text);
        Assert.NotEmpty(result.Lines);
        Assert.All(result.Lines, l => Assert.True(l.Bounds.Width > 0 && l.Bounds.Height > 0));
    }

    [Fact]
    public async Task Ocr_rejects_an_image_larger_than_the_engine_limit()
    {
        var huge = new PixelBuffer(11_000, 20);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => OcrService.RecognizeAsync(huge));
        Assert.Contains("limite", ex.Message);
    }

    [Fact]
    public void Flatten_bakes_every_kind_of_annotation_into_the_pixels()
    {
        PixelBuffer flattened = StaRunner.Run(() =>
        {
            PixelBuffer baseImage = NoiseImage(400, 300);
            var document = new EditorDocument(baseImage);
            document.Annotations.Add(new RectAnnotation { Rect = new RectD(20, 20, 100, 60), Color = "#FF00FF00", StrokeWidth = 6 });
            document.Annotations.Add(new ArrowAnnotation { Start = new PointD(150, 40), End = new PointD(300, 40), Color = "#FF0000FF", StrokeWidth = 5 });
            document.Annotations.Add(new StepAnnotation { Center = new PointD(60, 200), Number = 7, Color = "#FFFF0000", Radius = 18 });
            document.Annotations.Add(new TextAnnotation { Origin = new PointD(150, 150), Text = "Teste", FontSize = 28, Color = "#FFFFFF00" });
            document.Annotations.Add(new BlurAnnotation { Rect = new RectD(250, 200, 120, 80), BlockSize = 20 });

            var surface = new EditorSurface();
            surface.SetDocument(document);
            return surface.Flatten();
        });

        PixelBuffer reference = NoiseImage(400, 300);
        Assert.Equal(reference.Width, flattened.Width);
        Assert.Equal(reference.Height, flattened.Height);

        // Rectangle outline: left edge at x=20 must be the green stroke.
        Assert.Equal((0, 255, 0), RgbAt(flattened, 20, 50));
        // Arrow shaft: blue along y=40.
        Assert.Equal((0, 0, 255), RgbAt(flattened, 220, 40));
        // Step marker: red disc under the number.
        Assert.Equal((255, 0, 0), RgbAt(flattened, 48, 200));
        // Untouched corner keeps the original noise.
        Assert.Equal(RgbAt(reference, 390, 10), RgbAt(flattened, 390, 10));

        // Text: some yellow pixels appear in the text box area.
        Assert.True(CountPixels(flattened, new RectI(150, 150, 120, 40), p => p.R > 200 && p.G > 200 && p.B < 80) > 20,
            "the text annotation drew no yellow pixels");

        // Blur: a 20 px block is a single flat color, unlike the noisy original.
        Assert.True(DistinctColors(flattened, new RectI(250, 200, 20, 20)) <= 2, "blurred region still has detail");
        Assert.True(DistinctColors(reference, new RectI(250, 200, 20, 20)) > 50, "test image is not noisy enough");
    }

    [Fact]
    public void Flatten_without_annotations_returns_the_original_pixels()
    {
        PixelBuffer baseImage = NoiseImage(120, 90, seed: 3);
        PixelBuffer flattened = StaRunner.Run(() =>
        {
            var surface = new EditorSurface();
            surface.SetDocument(new EditorDocument(baseImage));
            return surface.Flatten();
        });
        Assert.True(TestImages.SamePixels(baseImage, flattened));
    }

    [Fact]
    public void Crop_then_undo_through_the_surface_restores_the_image()
    {
        (int afterCrop, int afterUndo) = StaRunner.Run(() =>
        {
            var surface = new EditorSurface();
            surface.SetDocument(new EditorDocument(NoiseImage(300, 200)));

            surface.Document.Annotations.Add(new RectAnnotation { Rect = new RectD(100, 100, 50, 50) });
            surface.Commit();

            // The crop tool stores the region as pending; apply it through the public API.
            surface.Tool = EditorTool.Crop;
            typeof(EditorSurface).GetProperty(nameof(EditorSurface.PendingCrop))!
                .SetValue(surface, new RectD(50, 50, 150, 100));
            surface.ApplyCrop();
            int cropped = surface.Document.Base.Width;

            surface.Undo();
            return (cropped, surface.Document.Base.Width);
        });

        Assert.Equal(150, afterCrop);
        Assert.Equal(300, afterUndo);
    }

    // ------------------------------------------------------------------ helpers

    private static PixelBuffer RenderText(string text, double fontSize)
    {
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 700, 100));
            var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), fontSize, Brushes.Black, 1.0);
            dc.DrawText(formatted, new Point(20, 20));
        }
        var target = new RenderTargetBitmap(700, 100, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        return PixelBuffer.FromBitmapSource(target);
    }

    private static PixelBuffer NoiseImage(int width, int height, int seed = 1)
    {
        var rng = new Random(seed);
        var image = new PixelBuffer(width, height);
        for (int i = 0; i < image.Data.Length; i += 4)
        {
            image.Data[i] = (byte)rng.Next(60, 200);
            image.Data[i + 1] = (byte)rng.Next(60, 200);
            image.Data[i + 2] = (byte)rng.Next(60, 200);
            image.Data[i + 3] = 255;
        }
        return image;
    }

    private static (int R, int G, int B) RgbAt(PixelBuffer image, int x, int y)
    {
        int i = (y * image.Width + x) * 4;
        return (image.Data[i + 2], image.Data[i + 1], image.Data[i]);
    }

    private static int CountPixels(PixelBuffer image, RectI area, Func<(int R, int G, int B), bool> predicate)
    {
        int count = 0;
        for (int y = area.Y; y < area.Bottom; y++)
            for (int x = area.X; x < area.Right; x++)
                if (predicate(RgbAt(image, x, y))) count++;
        return count;
    }

    private static int DistinctColors(PixelBuffer image, RectI area)
    {
        var colors = new HashSet<(int, int, int)>();
        for (int y = area.Y; y < area.Bottom; y++)
            for (int x = area.X; x < area.Right; x++)
                colors.Add(RgbAt(image, x, y));
        return colors.Count;
    }
}

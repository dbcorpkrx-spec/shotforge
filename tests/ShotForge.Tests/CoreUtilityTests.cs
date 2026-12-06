using System.IO;
using ShotForge.Core.Geometry;
using ShotForge.Core.Hotkeys;
using ShotForge.Core.Imaging;
using ShotForge.Core.Settings;

namespace ShotForge.Tests;

public class PixelBufferTests
{
    [Fact]
    public void Crop_returns_the_requested_pixels()
    {
        var buffer = new PixelBuffer(10, 10);
        TestImages.SetGray(buffer, 4, 5, 200);

        PixelBuffer crop = buffer.Crop(3, 4, 4, 4);

        Assert.Equal(4, crop.Width);
        Assert.Equal(200, crop.Data[((1 * 4) + 1) * 4]);
    }

    [Fact]
    public void Crop_clamps_to_the_image_and_rejects_an_empty_result()
    {
        var buffer = new PixelBuffer(10, 10);
        PixelBuffer clamped = buffer.Crop(-5, -5, 12, 12);
        Assert.Equal(7, clamped.Width);

        Assert.Throws<ArgumentException>(() => buffer.Crop(20, 20, 5, 5));
    }

    [Fact]
    public void Png_round_trip_is_lossless()
    {
        PixelBuffer page = TestImages.TallPage(120, 90);
        PixelBuffer decoded = PixelBuffer.FromPng(page.ToPng());
        Assert.True(TestImages.SamePixels(page, decoded));
    }

    [Fact]
    public void Pixelate_replaces_each_block_with_its_average_and_destroys_fine_detail()
    {
        // A 1-pixel checkerboard: the average of any even block is mid-gray.
        var buffer = new PixelBuffer(16, 16);
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                TestImages.SetGray(buffer, x, y, (byte)(((x + y) % 2) == 0 ? 0 : 254));

        PixelBuffer result = buffer.PixelateRegion(0, 0, 16, 16, 8);

        Assert.All(Enumerable.Range(0, 16 * 16), i => Assert.Equal(127, result.Data[i * 4]));
    }

    [Fact]
    public void Pixelate_handles_regions_that_are_not_a_multiple_of_the_block_size()
    {
        var buffer = new PixelBuffer(20, 20);
        PixelBuffer result = buffer.PixelateRegion(2, 2, 11, 7, 4);
        Assert.Equal(11, result.Width);
        Assert.Equal(7, result.Height);
    }

    [Fact]
    public void Gray_uses_luminance_weights()
    {
        var buffer = new PixelBuffer(1, 1);
        buffer.Data[0] = 0; buffer.Data[1] = 255; buffer.Data[2] = 0; buffer.Data[3] = 255; // pure green
        byte gray = buffer.ToGray()[0];
        Assert.InRange((int)gray, 148, 150);
    }
}

public class GeometryTests
{
    [Fact]
    public void Distance_to_a_segment_clamps_at_the_endpoints()
    {
        var a = new PointD(0, 0);
        var b = new PointD(10, 0);
        Assert.Equal(5, Geometry2D.DistanceToSegment(new PointD(5, 5), a, b), 6);
        Assert.Equal(5, Geometry2D.DistanceToSegment(new PointD(-5, 0), a, b), 6);
        Assert.Equal(5, Geometry2D.DistanceToSegment(new PointD(15, 0), a, b), 6);
    }

    [Fact]
    public void Simplify_removes_collinear_points_and_keeps_corners()
    {
        var points = new List<PointD>
        {
            new(0, 0), new(1, 0), new(2, 0), new(3, 0), new(4, 0),   // straight run
            new(4, 1), new(4, 2), new(4, 3), new(4, 4),               // turn
        };

        List<PointD> simplified = Geometry2D.Simplify(points, 0.1);

        Assert.Equal(new[] { new PointD(0, 0), new PointD(4, 0), new PointD(4, 4) }, simplified);
    }

    [Fact]
    public void Simplify_survives_a_very_long_stroke_without_recursion_overflow()
    {
        var points = Enumerable.Range(0, 200_000)
            .Select(i => new PointD(i, Math.Sin(i / 50.0) * 30))
            .ToList();

        List<PointD> simplified = Geometry2D.Simplify(points, 0.5);

        Assert.True(simplified.Count < points.Count);
        Assert.Equal(points[0], simplified[0]);
        Assert.Equal(points[^1], simplified[^1]);
    }

    [Fact]
    public void Rect_intersection()
    {
        var a = new RectD(0, 0, 10, 10);
        Assert.Equal(new RectD(5, 5, 5, 5), a.Intersect(new RectD(5, 5, 10, 10)));
        Assert.Null(a.Intersect(new RectD(20, 20, 5, 5)));
    }

    [Fact]
    public void Integer_rect_with_negative_origin_for_a_left_monitor()
    {
        var virtualScreen = new RectI(-1920, 0, 3840, 1080);
        Assert.True(virtualScreen.Contains(-100, 500));
        Assert.False(virtualScreen.Contains(1920, 500));
        Assert.Equal(new RectI(-100, 0, 100, 200), virtualScreen.Intersect(new RectI(-100, -50, 100, 250)));
    }
}

public class HotkeyGestureTests
{
    [Theory]
    [InlineData("Ctrl+Shift+1", 0x0002u | 0x0004u, 0x31u)]
    [InlineData("alt+F9", 0x0001u, 0x78u)]
    [InlineData("Win+Shift+S", 0x0008u | 0x0004u, 0x53u)]
    [InlineData("Ctrl+PrintScreen", 0x0002u, 0x2Cu)]
    public void Parses_common_combinations(string text, uint modifiers, uint virtualKey)
    {
        Assert.True(HotkeyGesture.TryParse(text, out HotkeyGesture gesture));
        Assert.Equal(modifiers, gesture.Modifiers);
        Assert.Equal(virtualKey, gesture.VirtualKey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl+Shift")]
    [InlineData("Ctrl+A+B")]
    [InlineData("Ctrl+NotAKey")]
    public void Rejects_invalid_text(string text) => Assert.False(HotkeyGesture.TryParse(text, out _));
}

public class AppSettingsTests
{
    [Fact]
    public void Missing_file_gives_defaults_with_all_hotkeys_valid()
    {
        AppSettings settings = AppSettings.Load(Path.Combine(Path.GetTempPath(), $"nope-{Guid.NewGuid():N}.json"));

        Assert.Equal(5, settings.Hotkeys.Count);
        Assert.All(settings.Hotkeys.Values, text => Assert.True(HotkeyGesture.TryParse(text, out _), text));
    }

    [Fact]
    public void Round_trip_and_forward_compatibility_with_a_partial_file()
    {
        string path = Path.Combine(Path.GetTempPath(), $"settings-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{ "OcrLanguage": "pt-BR", "Hotkeys": { "Region": "Ctrl+Alt+R" } }""");

            AppSettings loaded = AppSettings.Load(path);

            Assert.Equal("pt-BR", loaded.OcrLanguage);
            Assert.Equal("Ctrl+Alt+R", loaded.Hotkeys[HotkeyActions.Region]);
            Assert.Equal("Ctrl+PrintScreen", loaded.Hotkeys[HotkeyActions.GrabText]); // filled from defaults
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Corrupt_file_reports_the_path_in_the_error()
    {
        string path = Path.Combine(Path.GetTempPath(), $"settings-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{ not json");
            var ex = Assert.Throws<InvalidDataException>(() => AppSettings.Load(path));
            Assert.Contains(path, ex.Message);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Save_accepts_a_bare_file_name_without_a_directory()
    {
        string name = $"shotforge-settings-{Guid.NewGuid():N}.json";
        try
        {
            new AppSettings { OcrLanguage = "en-US" }.Save(name);
            Assert.Equal("en-US", AppSettings.Load(name).OcrLanguage);
        }
        finally { if (File.Exists(name)) File.Delete(name); }
    }
}

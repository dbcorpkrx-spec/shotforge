using System.IO;
using ShotForge.Core.Documents;
using ShotForge.Core.Geometry;
using ShotForge.Core.Imaging;

namespace ShotForge.Tests;

public class AnnotationTests
{
    [Fact]
    public void Arrow_hit_test_follows_the_line_not_the_bounding_box()
    {
        var arrow = new ArrowAnnotation { Start = new PointD(0, 0), End = new PointD(100, 100), StrokeWidth = 4 };

        Assert.True(arrow.HitTest(new PointD(50, 52), tolerance: 3));   // on the diagonal
        Assert.False(arrow.HitTest(new PointD(90, 10), tolerance: 3));  // inside the box, far from the line
    }

    [Fact]
    public void Unfilled_rect_is_hit_on_its_border_but_not_in_the_middle()
    {
        var rect = new RectAnnotation { Rect = new RectD(10, 10, 100, 80), StrokeWidth = 4, Filled = false };

        Assert.True(rect.HitTest(new PointD(10, 50), 3));
        Assert.True(rect.HitTest(new PointD(60, 90), 3));
        Assert.False(rect.HitTest(new PointD(60, 50), 3));
    }

    [Fact]
    public void Filled_rect_is_hit_anywhere_inside()
    {
        var rect = new RectAnnotation { Rect = new RectD(10, 10, 100, 80), Filled = true };
        Assert.True(rect.HitTest(new PointD(60, 50), 3));
        Assert.False(rect.HitTest(new PointD(200, 200), 3));
    }

    [Fact]
    public void Ellipse_hit_test_uses_the_curve()
    {
        var ellipse = new EllipseAnnotation { Rect = new RectD(0, 0, 200, 100), StrokeWidth = 4 };

        Assert.True(ellipse.HitTest(new PointD(100, 0), 3));    // top of the curve
        Assert.True(ellipse.HitTest(new PointD(200, 50), 3));   // right-most point
        Assert.False(ellipse.HitTest(new PointD(5, 5), 3));     // corner of the box, outside the curve
        Assert.False(ellipse.HitTest(new PointD(100, 50), 3));  // centre of an unfilled ellipse
    }

    [Fact]
    public void Dragging_a_box_corner_past_the_opposite_one_flips_the_rectangle()
    {
        var rect = new RectAnnotation { Rect = new RectD(100, 100, 50, 50) };

        rect.BeginResize(0); // top-left handle; anchor is the bottom-right corner (150,150)
        rect.MoveHandle(0, new PointD(200, 220));

        Assert.Equal(new RectD(150, 150, 50, 70), rect.Rect);
    }

    [Fact]
    public void Arrow_handles_move_their_own_endpoint()
    {
        var arrow = new ArrowAnnotation { Start = new PointD(10, 10), End = new PointD(50, 50) };
        arrow.MoveHandle(1, new PointD(80, 20));
        Assert.Equal(new PointD(80, 20), arrow.End);
        Assert.Equal(new PointD(10, 10), arrow.Start);
    }

    [Fact]
    public void Pen_translate_moves_every_point()
    {
        var pen = new PenAnnotation { Points = { new PointD(0, 0), new PointD(10, 5), new PointD(20, 0) } };
        pen.Translate(5, -2);
        Assert.Equal(new PointD(5, -2), pen.Points[0]);
        Assert.Equal(new PointD(25, -2), pen.Points[2]);
    }

    [Fact]
    public void Step_is_hit_inside_its_circle()
    {
        var step = new StepAnnotation { Center = new PointD(50, 50), Radius = 16, Number = 3 };
        Assert.True(step.HitTest(new PointD(60, 55), 2));
        Assert.False(step.HitTest(new PointD(80, 80), 2));
    }

    [Fact]
    public void Every_annotation_kind_survives_a_json_round_trip_with_its_type_and_values()
    {
        var originals = new Annotation[]
        {
            new ArrowAnnotation { Start = new PointD(1, 2), End = new PointD(30, 40), Color = "#FF112233", StrokeWidth = 6 },
            new LineAnnotation { Start = new PointD(5, 5), End = new PointD(9, 9) },
            new RectAnnotation { Rect = new RectD(1, 2, 3, 4), Filled = true, CornerRadius = 5 },
            new EllipseAnnotation { Rect = new RectD(10, 20, 30, 40) },
            new HighlightAnnotation { Rect = new RectD(0, 0, 100, 20) },
            new BlurAnnotation { Rect = new RectD(7, 8, 90, 30), BlockSize = 14 },
            new PenAnnotation { Points = { new PointD(1, 1), new PointD(2, 3) } },
            new TextAnnotation { Origin = new PointD(15, 25), Text = "olá\nmundo", FontSize = 18, Bold = true },
            new StepAnnotation { Center = new PointD(60, 60), Number = 4, Radius = 20 },
        };

        List<Annotation> restored = Annotation.DeserializeList(Annotation.SerializeList(originals));

        Assert.Equal(originals.Length, restored.Count);
        for (int i = 0; i < originals.Length; i++)
        {
            Assert.Equal(originals[i].GetType(), restored[i].GetType());
            Assert.Equal(originals[i].Id, restored[i].Id);
            Assert.Equal(originals[i].Color, restored[i].Color);
            Assert.Equal(originals[i].StrokeWidth, restored[i].StrokeWidth);
        }
        Assert.Equal(14, ((BlurAnnotation)restored[5]).BlockSize);
        Assert.Equal("olá\nmundo", ((TextAnnotation)restored[7]).Text);
        Assert.Equal(new PointD(2, 3), ((PenAnnotation)restored[6]).Points[1]);
    }

    [Fact]
    public void Clone_is_independent_of_the_original()
    {
        var original = new RectAnnotation { Rect = new RectD(0, 0, 10, 10) };
        var copy = (RectAnnotation)original.Clone();
        copy.Translate(50, 50);

        Assert.Equal(0, original.Rect.X);
        Assert.Equal(50, copy.Rect.X);
        Assert.Equal(original.Id, copy.Id);
    }
}

public class EditorDocumentTests
{
    private static PixelBuffer Gradient(int w, int h)
    {
        var buffer = new PixelBuffer(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                buffer.Data[i] = (byte)(x * 255 / Math.Max(1, w - 1));
                buffer.Data[i + 1] = (byte)(y * 255 / Math.Max(1, h - 1));
                buffer.Data[i + 2] = 99;
                buffer.Data[i + 3] = 255;
            }
        return buffer;
    }

    [Fact]
    public void Save_and_load_round_trip_keeps_pixels_and_annotations()
    {
        string path = Path.Combine(Path.GetTempPath(), $"shotforge-{Guid.NewGuid():N}.shotx");
        try
        {
            var doc = new EditorDocument(Gradient(64, 48));
            doc.Annotations.Add(new ArrowAnnotation { Start = new PointD(3, 4), End = new PointD(40, 30) });
            doc.Annotations.Add(new StepAnnotation { Center = new PointD(20, 20), Number = 2 });

            doc.Save(path);
            EditorDocument loaded = EditorDocument.Load(path);

            Assert.True(TestImages.SamePixels(doc.Base, loaded.Base));
            Assert.Equal(2, loaded.Annotations.Count);
            Assert.IsType<ArrowAnnotation>(loaded.Annotations[0]);
            Assert.Equal(2, ((StepAnnotation)loaded.Annotations[1]).Number);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Load_rejects_a_file_that_is_not_a_shotforge_document()
    {
        string path = Path.Combine(Path.GetTempPath(), $"shotforge-{Guid.NewGuid():N}.shotx");
        try
        {
            using (var zip = new System.IO.Compression.ZipArchive(File.Create(path), System.IO.Compression.ZipArchiveMode.Create))
                zip.CreateEntry("something-else.txt");

            var ex = Assert.Throws<InvalidDataException>(() => EditorDocument.Load(path));
            Assert.Contains("index.json", ex.Message);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Crop_moves_annotations_with_the_content_and_drops_the_ones_left_outside()
    {
        var doc = new EditorDocument(Gradient(200, 100));
        var inside = new RectAnnotation { Rect = new RectD(60, 30, 20, 20) };
        var outside = new RectAnnotation { Rect = new RectD(5, 5, 10, 10) };
        doc.Annotations.Add(inside);
        doc.Annotations.Add(outside);

        doc.Crop(new RectD(50, 20, 100, 60));

        Assert.Equal(100, doc.Base.Width);
        Assert.Equal(60, doc.Base.Height);
        Assert.Single(doc.Annotations);
        Assert.Equal(new RectD(10, 10, 20, 20), ((RectAnnotation)doc.Annotations[0]).Rect);
    }

    [Fact]
    public void Next_step_number_continues_after_the_highest_existing_one()
    {
        var doc = new EditorDocument(new PixelBuffer(10, 10));
        Assert.Equal(1, doc.NextStepNumber());
        doc.Annotations.Add(new StepAnnotation { Number = 1 });
        doc.Annotations.Add(new StepAnnotation { Number = 5 });
        Assert.Equal(6, doc.NextStepNumber());
    }
}

public class DocumentHistoryTests
{
    [Fact]
    public void Undo_and_redo_walk_through_committed_states()
    {
        var doc = new EditorDocument(new PixelBuffer(50, 50));
        var history = new DocumentHistory(doc);

        doc.Annotations.Add(new LineAnnotation { Start = new PointD(0, 0), End = new PointD(10, 10) });
        history.Commit(doc);
        doc.Annotations.Add(new StepAnnotation { Number = 1 });
        history.Commit(doc);

        Assert.Equal(2, doc.Annotations.Count);
        Assert.True(history.Undo(doc));
        Assert.Single(doc.Annotations);
        Assert.True(history.Undo(doc));
        Assert.Empty(doc.Annotations);
        Assert.False(history.Undo(doc));

        Assert.True(history.Redo(doc));
        Assert.True(history.Redo(doc));
        Assert.Equal(2, doc.Annotations.Count);
        Assert.False(history.Redo(doc));
    }

    [Fact]
    public void A_new_action_after_undo_discards_the_redo_branch()
    {
        var doc = new EditorDocument(new PixelBuffer(50, 50));
        var history = new DocumentHistory(doc);

        doc.Annotations.Add(new StepAnnotation { Number = 1 });
        history.Commit(doc);
        history.Undo(doc);

        doc.Annotations.Add(new StepAnnotation { Number = 9 });
        history.Commit(doc);

        Assert.False(history.CanRedo);
    }

    [Fact]
    public void Committing_without_changes_does_not_create_an_undo_step()
    {
        var doc = new EditorDocument(new PixelBuffer(50, 50));
        var history = new DocumentHistory(doc);

        history.Commit(doc);
        history.Commit(doc);

        Assert.False(history.CanUndo);
    }

    [Fact]
    public void Undo_restores_the_image_after_a_crop()
    {
        var doc = new EditorDocument(new PixelBuffer(100, 80));
        var history = new DocumentHistory(doc);

        doc.Crop(new RectD(10, 10, 40, 30));
        history.Commit(doc);
        Assert.Equal(40, doc.Base.Width);

        history.Undo(doc);
        Assert.Equal(100, doc.Base.Width);
        Assert.Equal(80, doc.Base.Height);
    }
}

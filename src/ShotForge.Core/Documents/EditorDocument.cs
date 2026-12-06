using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using ShotForge.Core.Geometry;
using ShotForge.Core.Imaging;

namespace ShotForge.Core.Documents;

/// <summary>Immutable capture of the document state used by undo/redo.</summary>
public sealed record DocumentSnapshot(PixelBuffer Base, string AnnotationsJson);

/// <summary>
/// A captured image plus its editable annotations.
/// On disk this is a <c>.shotx</c> file: a ZIP holding <c>base.png</c> and <c>index.json</c>.
/// The original pixels stay in the file, so a blurred region can be edited again later;
/// use "Export" for a flattened image that is safe to share.
/// </summary>
public sealed class EditorDocument
{
    public const int FormatVersion = 1;
    public const string Extension = ".shotx";

    public PixelBuffer Base { get; private set; }
    public List<Annotation> Annotations { get; } = new();

    public EditorDocument(PixelBuffer baseImage)
    {
        Base = baseImage ?? throw new ArgumentNullException(nameof(baseImage));
    }

    public int NextStepNumber() =>
        Annotations.OfType<StepAnnotation>().Select(s => s.Number).DefaultIfEmpty(0).Max() + 1;

    public DocumentSnapshot TakeSnapshot() => new(Base, Annotation.SerializeList(Annotations));

    public void Restore(DocumentSnapshot snapshot)
    {
        Base = snapshot.Base;
        Annotations.Clear();
        Annotations.AddRange(Annotation.DeserializeList(snapshot.AnnotationsJson));
    }

    /// <summary>
    /// Keeps only the given region of the image. Annotations move with the content;
    /// those left entirely outside the new bounds are dropped.
    /// </summary>
    public void Crop(RectD region)
    {
        int x = (int)Math.Round(region.X), y = (int)Math.Round(region.Y);
        int w = (int)Math.Round(region.Width), h = (int)Math.Round(region.Height);
        PixelBuffer cropped = Base.Crop(x, y, w, h);

        // Crop clamps to the image, so measure the real origin it used.
        int originX = Math.Clamp(x, 0, Base.Width), originY = Math.Clamp(y, 0, Base.Height);
        var newBounds = new RectD(0, 0, cropped.Width, cropped.Height);

        foreach (Annotation annotation in Annotations)
            annotation.Translate(-originX, -originY);
        Annotations.RemoveAll(a => !a.Bounds.IntersectsWith(newBounds));
        Base = cropped;
    }

    public void Save(string path)
    {
        using var file = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var zip = new ZipArchive(file, ZipArchiveMode.Create);

        var index = new IndexFile(FormatVersion, Base.Width, Base.Height, Annotations);
        WriteEntry(zip, "index.json", JsonSerializer.SerializeToUtf8Bytes(index, Annotation.JsonOptions));
        // PNG is already compressed, so store it as-is instead of deflating twice.
        WriteEntry(zip, "base.png", Base.ToPng(), CompressionLevel.NoCompression);
    }

    public static EditorDocument Load(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);

        ZipArchiveEntry indexEntry = zip.GetEntry("index.json")
            ?? throw new InvalidDataException($"{Path.GetFileName(path)} is not a ShotForge document (index.json missing).");
        ZipArchiveEntry baseEntry = zip.GetEntry("base.png")
            ?? throw new InvalidDataException($"{Path.GetFileName(path)} is damaged (base.png missing).");

        IndexFile index;
        using (Stream s = indexEntry.Open())
            index = JsonSerializer.Deserialize<IndexFile>(s, Annotation.JsonOptions)
                ?? throw new InvalidDataException("index.json is empty.");

        if (index.Version > FormatVersion)
            throw new InvalidDataException($"Document version {index.Version} is newer than this build understands ({FormatVersion}).");

        PixelBuffer image;
        using (Stream s = baseEntry.Open())
        using (var copy = new MemoryStream())
        {
            s.CopyTo(copy);
            image = PixelBuffer.FromPng(copy.ToArray());
        }

        var document = new EditorDocument(image);
        document.Annotations.AddRange(index.Annotations);
        return document;
    }

    /// <summary>Reads only the base image, for library thumbnails (skips annotation parsing).</summary>
    public static byte[]? ReadBasePng(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        ZipArchiveEntry? entry = zip.GetEntry("base.png");
        if (entry is null) return null;
        using Stream s = entry.Open();
        using var copy = new MemoryStream();
        s.CopyTo(copy);
        return copy.ToArray();
    }

    private static void WriteEntry(ZipArchive zip, string name, byte[] content, CompressionLevel level = CompressionLevel.Optimal)
    {
        ZipArchiveEntry entry = zip.CreateEntry(name, level);
        using Stream s = entry.Open();
        s.Write(content, 0, content.Length);
    }

    internal sealed record IndexFile(int Version, int Width, int Height, List<Annotation> Annotations);
}

/// <summary>Undo/redo over whole-document snapshots. Base images are shared by reference, so snapshots stay cheap.</summary>
public sealed class DocumentHistory
{
    private readonly Stack<DocumentSnapshot> _undo = new();
    private readonly Stack<DocumentSnapshot> _redo = new();
    private DocumentSnapshot _current;

    public DocumentHistory(EditorDocument document)
    {
        _current = document.TakeSnapshot();
    }

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Call after each completed user action (mouse up, text committed, crop applied).</summary>
    public void Commit(EditorDocument document)
    {
        DocumentSnapshot snapshot = document.TakeSnapshot();
        if (ReferenceEquals(snapshot.Base, _current.Base) && snapshot.AnnotationsJson == _current.AnnotationsJson)
            return; // nothing actually changed
        _undo.Push(_current);
        _current = snapshot;
        _redo.Clear();
    }

    public bool Undo(EditorDocument document)
    {
        if (_undo.Count == 0) return false;
        _redo.Push(_current);
        _current = _undo.Pop();
        document.Restore(_current);
        return true;
    }

    public bool Redo(EditorDocument document)
    {
        if (_redo.Count == 0) return false;
        _undo.Push(_current);
        _current = _redo.Pop();
        document.Restore(_current);
        return true;
    }
}

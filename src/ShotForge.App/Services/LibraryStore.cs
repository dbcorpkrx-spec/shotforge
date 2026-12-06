using System.IO;
using ShotForge.Core.Documents;

namespace ShotForge.App.Services;

/// <summary>The folder where every capture is saved the moment it is taken, so nothing is lost if the editor is closed.</summary>
internal sealed class LibraryStore
{
    public LibraryStore(string folder)
    {
        Folder = folder;
        Directory.CreateDirectory(folder);
    }

    public string Folder { get; }

    /// <summary>A unique, sortable file name; milliseconds avoid collisions when two captures happen in one second.</summary>
    public string NewCapturePath() =>
        Path.Combine(Folder, $"Captura {DateTime.Now:yyyy-MM-dd HH.mm.ss.fff}.png");

    public IReadOnlyList<FileInfo> List()
    {
        var folder = new DirectoryInfo(Folder);
        if (!folder.Exists) return Array.Empty<FileInfo>();

        // A .shotx next to a .png of the same name is the edited version of that capture: show it once, as the .shotx.
        var files = folder.EnumerateFiles("*.png").Concat(folder.EnumerateFiles("*" + EditorDocument.Extension)).ToList();
        var editable = files.Where(f => f.Extension.Equals(EditorDocument.Extension, StringComparison.OrdinalIgnoreCase))
            .Select(f => Path.GetFileNameWithoutExtension(f.Name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return files
            .Where(f => !f.Extension.Equals(".png", StringComparison.OrdinalIgnoreCase)
                        || !editable.Contains(Path.GetFileNameWithoutExtension(f.Name)))
            .OrderByDescending(f => f.LastWriteTime)
            .ToList();
    }
}

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ShotForge.App.Services;
using ShotForge.Core.Documents;

namespace ShotForge.App.Library;

internal sealed class LibraryItem : INotifyPropertyChanged
{
    private ImageSource? _thumbnail;

    public LibraryItem(FileInfo file) => File = file;

    public FileInfo File { get; }
    public string Title => Path.GetFileNameWithoutExtension(File.Name);

    public string Subtitle =>
        $"{File.LastWriteTime:dd/MM/yyyy HH:mm}  ·  {(File.Extension.Equals(EditorDocument.Extension, StringComparison.OrdinalIgnoreCase) ? "editável" : "PNG")}  ·  {FormatSize(File.Length)}";

    public ImageSource? Thumbnail
    {
        get => _thumbnail;
        set { _thumbnail = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumbnail))); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private static string FormatSize(long bytes) =>
        bytes < 1024 * 1024 ? $"{bytes / 1024.0:0} KB" : $"{bytes / 1024.0 / 1024.0:0.0} MB";
}

public partial class LibraryWindow : Window
{
    private readonly LibraryStore _store;
    private readonly Action<string> _open;
    private int _generation;

    internal LibraryWindow(LibraryStore store, Action<string> openFile)
    {
        InitializeComponent();
        WindowBackdrop.Apply(this);
        _store = store;
        _open = openFile;
        FolderText.Text = store.Folder;
        Loaded += (_, _) => Refresh();
        Activated += (_, _) => Refresh(); // pick up captures taken while this window was in the background
    }

    private void Refresh()
    {
        IReadOnlyList<FileInfo> files = _store.List();

        // Set before the "nothing changed" early return: an empty library compares equal to the empty list shown at first
        // open, and the hint would otherwise never appear.
        EmptyText.Visibility = files.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = "Nenhuma captura ainda. Use os atalhos de captura ou o menu do ícone na bandeja do sistema. " +
                         "Para mudar os atalhos: botão direito no ícone → Configurações de atalhos.";

        // Keep the selection and scroll position when nothing changed (Activated fires on every focus change).
        if (Items.Items.Count == files.Count &&
            Items.Items.Cast<LibraryItem>().Select(i => i.File.FullName + i.File.LastWriteTimeUtc.Ticks)
                .SequenceEqual(files.Select(f => f.FullName + f.LastWriteTimeUtc.Ticks)))
            return;

        int generation = ++_generation;
        var items = files.Select(f => new LibraryItem(f)).ToList();
        Items.ItemsSource = items;

        // Decode thumbnails off the UI thread, newest first; a newer refresh abandons the older batch.
        _ = Task.Run(() =>
        {
            foreach (LibraryItem item in items)
            {
                if (generation != _generation) return;
                ImageSource? thumb = LoadThumbnail(item.File);
                Dispatcher.BeginInvoke(() => { if (generation == _generation) item.Thumbnail = thumb; });
            }
        });
    }

    private static ImageSource? LoadThumbnail(FileInfo file)
    {
        try
        {
            using Stream source = file.Extension.Equals(EditorDocument.Extension, StringComparison.OrdinalIgnoreCase)
                ? new MemoryStream(EditorDocument.ReadBasePng(file.FullName) ?? Array.Empty<byte>())
                : new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.StreamSource = source;
            bitmap.DecodePixelWidth = 448; // 2x the card width so it stays sharp on high-DPI screens
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
            bitmap.Freeze(); // required to hand the image to the UI thread
            return bitmap;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidDataException or UnauthorizedAccessException)
        {
            return null; // a damaged or half-written file just gets an empty thumbnail
        }
    }

    private IEnumerable<LibraryItem> SelectedItems => Items.SelectedItems.Cast<LibraryItem>();

    private void OnItemDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(Items, source) is not null)
            OpenSelected();
    }

    private void OpenSelected()
    {
        foreach (LibraryItem item in SelectedItems) _open(item.File.FullName);
    }

    private void OnMenuOpen(object sender, RoutedEventArgs e) => OpenSelected();

    private void OnMenuReveal(object sender, RoutedEventArgs e)
    {
        if (SelectedItems.FirstOrDefault() is { } item)
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.File.FullName}\"") { UseShellExecute = true });
    }

    private void OnMenuDelete(object sender, RoutedEventArgs e) => DeleteSelected();

    private void DeleteSelected()
    {
        var items = SelectedItems.ToList();
        if (items.Count == 0) return;

        string what = items.Count == 1 ? $"“{items[0].Title}”" : $"{items.Count} capturas";
        if (MessageBox.Show(this, $"Excluir {what}?\n\nO PNG e o projeto editável com o mesmo nome serão apagados.",
                "ShotForge", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;

        foreach (LibraryItem item in items)
        {
            string stem = Path.Combine(item.File.DirectoryName!, Path.GetFileNameWithoutExtension(item.File.Name));
            foreach (string path in new[] { stem + ".png", stem + EditorDocument.Extension })
            {
                try { if (File.Exists(path)) File.Delete(path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    MessageBox.Show(this, $"Não foi possível excluir {Path.GetFileName(path)}:\n{ex.Message}", "ShotForge",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
        Items.ItemsSource = null;
        Refresh();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete) { DeleteSelected(); e.Handled = true; }
        else if (e.Key == Key.Enter) { OpenSelected(); e.Handled = true; }
        else if (e.Key == Key.F5) { Items.ItemsSource = null; Refresh(); e.Handled = true; }
    }

    private void OnRefresh(object sender, RoutedEventArgs e) { Items.ItemsSource = null; Refresh(); }

    private void OnOpenFolder(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_store.Folder}\"") { UseShellExecute = true });
}

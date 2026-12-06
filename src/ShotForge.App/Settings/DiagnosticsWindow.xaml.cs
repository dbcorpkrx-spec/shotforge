using System.Diagnostics;
using System.IO;
using System.Windows;
using ShotForge.App.Services;
using ShotForge.Core.Hotkeys;
using ShotForge.Core.Settings;

namespace ShotForge.App.Settings;

public partial class DiagnosticsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Func<IReadOnlyList<HotkeyStatusRow>> _hotkeyRows;

    /// <param name="hotkeyRows">Evaluated on every refresh, so the report shows the hotkeys as they are now.</param>
    public DiagnosticsWindow(AppSettings settings, Func<IReadOnlyList<HotkeyStatusRow>> hotkeyRows)
    {
        InitializeComponent();
        WindowBackdrop.Apply(this);
        _settings = settings;
        _hotkeyRows = hotkeyRows;
        Loaded += (_, _) => Refresh();
    }

    private void Refresh()
    {
        Cursor = System.Windows.Input.Cursors.Wait;
        try
        {
            ReportBox.Text = DiagnosticsReport.Collect(_settings, _hotkeyRows());
            ReportBox.CaretIndex = 0;
            CopyNote.Text = "";
        }
        finally
        {
            Cursor = null;
        }
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => Refresh();

    private void OnCopy(object sender, RoutedEventArgs e) =>
        CopyNote.Text = ClipboardHelper.TrySetText(ReportBox.Text) ? "Copiado." : "A área de transferência está ocupada; tente de novo.";

    private void OnOpenData(object sender, RoutedEventArgs e)
    {
        string folder = Path.GetDirectoryName(AppSettings.DefaultPath)!;
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}

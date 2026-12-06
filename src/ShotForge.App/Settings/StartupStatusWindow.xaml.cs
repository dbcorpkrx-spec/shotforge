using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ShotForge.App.Services;
using ShotForge.Core.Hotkeys;

namespace ShotForge.App.Settings;

/// <summary>
/// Shown on the first run and whenever hotkeys fail in a new way. A tray-only program gives no sign that it is running, so
/// this is where the user learns where it lives, what the hotkeys are, and which ones Windows or another program refused.
/// </summary>
public partial class StartupStatusWindow : Window
{
    private static readonly Brush Good = new SolidColorBrush(Color.FromRgb(0x81, 0xC7, 0x84));
    private static readonly Brush Bad = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x80));
    private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(0x9A, 0xA0, 0xA6));
    private static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(0xE8, 0xEA, 0xED));

    /// <param name="printScreenMayBeIntercepted">A bare Print Screen is bound and the Windows setting is not known to be off.</param>
    public StartupStatusWindow(IReadOnlyList<HotkeyStatusRow> rows, bool printScreenMayBeIntercepted = false)
    {
        InitializeComponent();
        WindowBackdrop.Apply(this);

        foreach (HotkeyStatusRow row in rows) Rows.Children.Add(BuildRow(row));

        if (printScreenMayBeIntercepted)
        {
            InterceptPanel.Visibility = Visibility.Visible;
            WindowsButton.Visibility = Visibility.Visible;
        }

        List<HotkeyStatusRow> problems = rows.Where(r => r.IsProblem).ToList();
        if (problems.Count > 0)
        {
            Heading.Text = "O ShotForge iniciou, mas alguns atalhos não funcionam";
            ProblemPanel.Visibility = Visibility.Visible;
            ProblemText.Text = problems.Count == 1
                ? "Um atalho não pôde ser registrado: outro programa (ou o próprio Windows) já o usa, ou ele não é válido. Escolha outra combinação em “Configurações de atalhos”."
                : $"{problems.Count} atalhos não puderam ser registrados: outro programa (ou o próprio Windows) já os usa, ou eles não são válidos. Escolha outras combinações em “Configurações de atalhos”.";

            if (problems.Any(p => p.InvolvesPrintScreen))
            {
                PrintScreenHelp.Visibility = Visibility.Visible;
                WindowsButton.Visibility = Visibility.Visible;
            }
        }
    }

    /// <summary>True when the user asked to open the hotkey settings (the caller opens them after this window closes).</summary>
    public bool OpenSettingsRequested { get; private set; }

    private static UIElement BuildRow(HotkeyStatusRow row)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        (string icon, Brush color, string status) = row.State switch
        {
            HotkeyRowState.Working => ("✔", Good, ""),
            HotkeyRowState.InUse => ("✖", Bad, "em uso por outro programa"),
            HotkeyRowState.Invalid => ("✖", Bad, "atalho inválido"),
            _ => ("–", Muted, "sem atalho"),
        };

        var iconBlock = new TextBlock { Text = icon, Foreground = color, FontWeight = FontWeights.Bold, FontSize = 15 };
        var label = new TextBlock { Text = row.Label, Foreground = Ink, FontSize = 14 };
        var key = new TextBlock
        {
            Text = row.Hotkey.Length == 0 ? "—" : row.Hotkey,
            Foreground = row.IsProblem ? Bad : Ink,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 14,
        };
        var state = new TextBlock { Text = status, Foreground = color, FontSize = 13 };

        Grid.SetColumn(label, 1);
        Grid.SetColumn(key, 2);
        Grid.SetColumn(state, 3);
        foreach (UIElement e in new UIElement[] { iconBlock, label, key, state }) grid.Children.Add(e);
        return grid;
    }

    private void OnOpenSettings(object sender, RoutedEventArgs e)
    {
        OpenSettingsRequested = true;
        Close();
    }

    private void OnOpenWindowsSettings(object sender, RoutedEventArgs e)
    {
        // The Settings page for keyboard accessibility, where the Print Screen option lives.
        try { Process.Start(new ProcessStartInfo("ms-settings:easeofaccess-keyboard") { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { /* no Settings app (rare editions): the text above still explains the path */ }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}

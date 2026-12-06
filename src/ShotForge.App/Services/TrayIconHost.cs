using System.IO;
using ShotForge.Core.Settings;

namespace ShotForge.App.Services;

/// <summary>
/// The notification-area icon and its menu. Uses System.Windows.Forms.NotifyIcon, spelled out in full below because
/// both WPF and WinForms define types with the same names.
/// </summary>
internal sealed class TrayIconHost : IDisposable
{
    private readonly System.Windows.Forms.NotifyIcon _icon;
    private readonly System.Drawing.Icon _iconImage;
    private readonly Dictionary<string, System.Windows.Forms.ToolStripMenuItem> _actionItems = new();

    public TrayIconHost(
        AppSettings settings,
        IReadOnlyDictionary<string, Action> captureActions,
        Action openLibrary, Action openSettings, Action openDiagnostics, Action openSettingsFile, Action exit)
    {
        _iconImage = LoadIcon();

        var menu = new System.Windows.Forms.ContextMenuStrip();
        foreach (string action in HotkeyActions.All)
        {
            System.Windows.Forms.ToolStripMenuItem item = AddItem(menu, HotkeyActions.Label(action), captureActions[action]);
            _actionItems[action] = item;
        }
        RefreshShortcuts(settings.Hotkeys);

        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        AddItem(menu, "Biblioteca de capturas", openLibrary, runImmediately: true);
        AddItem(menu, "Configurações de atalhos…", openSettings, runImmediately: true);
        AddItem(menu, "Diagnóstico…", openDiagnostics, runImmediately: true);
        AddItem(menu, "Abrir arquivo de configuração", openSettingsFile, runImmediately: true);
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        AddItem(menu, "Sair", exit, runImmediately: true);

        _icon = new System.Windows.Forms.NotifyIcon
        {
            Icon = _iconImage,
            Text = "ShotForge",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _icon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Left) openLibrary();
        };
    }

    /// <summary>Updates the shortcut text shown next to each capture item after the hotkeys changed.</summary>
    public void RefreshShortcuts(IReadOnlyDictionary<string, string> hotkeys)
    {
        foreach ((string action, System.Windows.Forms.ToolStripMenuItem item) in _actionItems)
            item.ShortcutKeyDisplayString = hotkeys.TryGetValue(action, out string? text) ? text : "";
    }

    public void Notify(string title, string text, bool isError)
    {
        _icon.ShowBalloonTip(4000, title, text,
            isError ? System.Windows.Forms.ToolTipIcon.Warning : System.Windows.Forms.ToolTipIcon.Info);
    }

    /// <param name="runImmediately">Capture actions wait briefly for the menu to finish fading out, otherwise the
    /// menu itself would appear in the screenshot. Window-opening actions have no such problem.</param>
    private static System.Windows.Forms.ToolStripMenuItem AddItem(
        System.Windows.Forms.ContextMenuStrip menu, string text, Action action, bool runImmediately = false)
    {
        var item = new System.Windows.Forms.ToolStripMenuItem(text);
        item.Click += (_, _) =>
        {
            if (runImmediately) { action(); return; }
            System.Windows.Application.Current.Dispatcher.BeginInvoke(async () =>
            {
                await Task.Delay(350);
                action();
            });
        };
        menu.Items.Add(item);
        return item;
    }

    /// <summary>Loads the embedded icon at the small-icon size Windows wants for the current DPI (16, 20, 24 ... px).</summary>
    private static System.Drawing.Icon LoadIcon()
    {
        try
        {
            var resource = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/ShotForge.ico"))
                ?? throw new InvalidOperationException("O ícone do aplicativo não está embutido no executável.");
            using Stream stream = resource.Stream;
            return new System.Drawing.Icon(stream, System.Windows.Forms.SystemInformation.SmallIconSize);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException)
        {
            // A missing icon must never keep the program from starting: without the tray icon the user could not reach
            // the menu at all. Fall back to the generic application icon and leave a trace in the log.
            ErrorLog.Write(ex, "Ícone da bandeja não carregou; usando o ícone padrão");
            return (System.Drawing.Icon)System.Drawing.SystemIcons.Application.Clone();
        }
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _iconImage.Dispose();
    }
}

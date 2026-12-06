using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using ShotForge.App.Library;
using ShotForge.App.Services;
using ShotForge.App.Settings;
using ShotForge.Core.Hotkeys;
using ShotForge.Core.Settings;

namespace ShotForge.App;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private AppSettings _settings = new();
    private HotkeyManager? _hotkeys;
    private HotkeyBindings? _bindings;
    private TrayIconHost? _tray;
    private LibraryWindow? _libraryWindow;
    private SettingsWindow? _settingsWindow;
    private LibraryStore? _library;
    private CaptureWorkflow? _workflow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;

        // A tray program that fails half-way is the worst case: the process stays alive with no icon and no hotkeys,
        // and nothing tells the user. Any failure while starting therefore ends the program with a visible explanation.
        try
        {
            if (!StartCore()) Shutdown();
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Falha ao iniciar");
            MessageBox.Show($"O ShotForge não conseguiu iniciar:\n\n{ex.Message}\n\nDetalhes em {ErrorLog.Path}",
                "ShotForge", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    /// <returns>False when another copy is already running and this one should exit.</returns>
    private bool StartCore()
    {
        // A second copy would fight the first one over the same hotkeys, so just tell the user and leave.
        _singleInstance = new Mutex(true, @"Local\ShotForge.SingleInstance", out bool isFirst);
        if (!isFirst)
        {
            MessageBox.Show("O ShotForge já está em execução (veja o ícone na bandeja do sistema, perto do relógio; se não aparecer, clique na seta ^).",
                "ShotForge", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        _settings = LoadSettings();
        try
        {
            _library = new LibraryStore(_settings.LibraryFolder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            MessageBox.Show($"Não foi possível usar a pasta de capturas:\n{_settings.LibraryFolder}\n\n{ex.Message}\n\nUsando a pasta padrão.",
                "ShotForge", MessageBoxButton.OK, MessageBoxImage.Warning);
            _settings.LibraryFolder = new AppSettings().LibraryFolder;
            _library = new LibraryStore(_settings.LibraryFolder);
        }

        _hotkeys = new HotkeyManager();
        _workflow = new CaptureWorkflow(_settings, _library, _hotkeys, Announce);

        // One table drives both the global hotkeys and the tray menu, so they cannot drift apart.
        var captureActions = new Dictionary<string, Action>
        {
            [HotkeyActions.Region] = () => _workflow.CaptureRegion(windowOnly: false),
            [HotkeyActions.Fullscreen] = () => _workflow.CaptureFullscreen(),
            [HotkeyActions.Window] = () => _workflow.CaptureRegion(windowOnly: true),
            [HotkeyActions.Scrolling] = () => _workflow.CaptureScrolling(),
            [HotkeyActions.GrabText] = () => _workflow.GrabText(),
        };

        _bindings = new HotkeyBindings(_hotkeys, captureActions);
        _tray = new TrayIconHost(_settings, captureActions, ShowLibrary, ShowSettings, ShowDiagnostics, OpenSettingsFile, () => Shutdown());

        IReadOnlyList<HotkeyBindingFailure> failures = _bindings.Apply(_settings.Hotkeys);
        IReadOnlyList<HotkeyStatusRow> rows = HotkeyStatus.Build(_settings.Hotkeys, failures);

        if (EnsurePrintScreenAvailable(rows) && failures.Any(f => f.Action is not null && rows.Any(r => r.Action == f.Action && r.IsBarePrintScreen)))
        {
            failures = _bindings.Apply(_settings.Hotkeys);
            rows = HotkeyStatus.Build(_settings.Hotkeys, failures);
        }

        foreach (HotkeyBindingFailure failure in failures)
            ErrorLog.Info($"Atalho não registrado: {HotkeyActions.Label(failure.Action)} = {failure.Text} ({failure.Reason})");

        bool printScreenAdvice = PrintScreenAdvisor.MayBeIntercepted(PrintScreenSettingReader.Read(), rows);
        if (StartupNotice.ShouldShow(_settings, failures, printScreenAdvice)) ShowStartupStatus(failures, rows, printScreenAdvice);
        return true;
    }

    /// <summary>
    /// Errors get a message box, not just a tray balloon: balloons are silently dropped by Focus Assist / Do Not Disturb,
    /// and a capture that fails without any visible sign looks exactly like a program that does nothing.
    /// </summary>
    private void Announce(string title, string text, bool isError)
    {
        if (isError) MessageBox.Show(text, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        else _tray?.Notify(title, text, isError: false);
    }

    private AppSettings LoadSettings()
    {
        try
        {
            return AppSettings.Load();
        }
        catch (InvalidDataException ex)
        {
            MessageBox.Show($"{ex.Message}\n\nO ShotForge vai usar as configurações padrão nesta execução. O arquivo não foi alterado.",
                "ShotForge", MessageBoxButton.OK, MessageBoxImage.Warning);
            return new AppSettings();
        }
    }

    // ------------------------------------------------------------------ windows

    private void ShowStartupStatus(IReadOnlyList<HotkeyBindingFailure> failures, IReadOnlyList<HotkeyStatusRow> rows, bool printScreenAdvice)
    {
        var window = new StartupStatusWindow(rows, printScreenAdvice);
        window.Closed += (_, _) =>
        {
            // Remember what the user has now been told, so a hotkey that stays taken is explained once, not at every login.
            StartupNotice.Acknowledge(_settings, failures, printScreenAdvice);
            try { _settings.Save(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ErrorLog.Write(ex, "Não foi possível gravar as configurações"); }

            if (window.OpenSettingsRequested) ShowSettings();
        };
        window.Show();
        window.Activate();
    }

    private void ShowDiagnostics()
    {
        var window = new DiagnosticsWindow(_settings, () => HotkeyStatus.Build(_settings.Hotkeys, _bindings!.Failures));
        window.Show();
        window.Activate();
    }

    private void ShowLibrary()
    {
        if (_libraryWindow is { IsLoaded: true })
        {
            _libraryWindow.WindowState = WindowState.Normal;
            _libraryWindow.Activate();
            return;
        }
        _libraryWindow = new LibraryWindow(_library!, path => _workflow!.OpenFile(path));
        _libraryWindow.Closed += (_, _) => _libraryWindow = null;
        _libraryWindow.Show();
    }

    private void ShowSettings()
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return;
        }

        // While keys are being recorded, an active hotkey would be taken by Windows (and run its action) before the
        // window could read the keystroke, so nothing could be re-recorded. Released here, restored after the dialog.
        _bindings!.Suspend();
        try
        {
            var window = new SettingsWindow(_settings.Hotkeys, map => _bindings.TryReplace(map));
            _settingsWindow = window;

            if (window.ShowDialog() == true) CommitHotkeys(window.Result!);
        }
        finally
        {
            _settingsWindow = null;
            _bindings.Resume(); // no-op when Save already applied a new set
        }
    }

    private void CommitHotkeys(IReadOnlyDictionary<string, string> hotkeys)
    {
        _settings.Hotkeys = new Dictionary<string, string>(hotkeys);
        _tray?.RefreshShortcuts(_settings.Hotkeys);
        EnsurePrintScreenAvailable(HotkeyStatus.Build(_settings.Hotkeys, _bindings!.Failures));

        try
        {
            _settings.Save();
            _tray?.Notify("Atalhos atualizados", "As novas combinações já estão valendo.", false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The hotkeys are active for this session either way; say plainly that they will not survive a restart.
            MessageBox.Show($"Os atalhos novos já estão ativos, mas não foi possível gravá-los em\n{AppSettings.DefaultPath}\n\n{ex.Message}\n\n" +
                            "Eles voltarão aos valores antigos na próxima vez que o ShotForge iniciar.",
                "ShotForge", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static bool EnsurePrintScreenAvailable(IReadOnlyList<HotkeyStatusRow> rows)
    {
        if (!PrintScreenAdvisor.MayBeIntercepted(PrintScreenSettingReader.Read(), rows)) return false;
        if (!PrintScreenSettingReader.TryDisableWindowsSnipping()) return false;
        ErrorLog.Info("Opção do Windows 'Usar o botão Print Screen para abrir a captura de tela' desativada no Registro.");
        return true;
    }

    private void OpenSettingsFile()
    {
        if (!File.Exists(AppSettings.DefaultPath)) _settings.Save(); // write the defaults so there is something to edit
        Process.Start(new ProcessStartInfo(AppSettings.DefaultPath) { UseShellExecute = true });
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        ErrorLog.Write(e.Exception, "Erro não tratado");
        MessageBox.Show($"Ocorreu um erro inesperado:\n\n{e.Exception.Message}\n\nDetalhes em {ErrorLog.Path}",
            "ShotForge", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true; // the tray app should survive a bug in one window
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _hotkeys?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}

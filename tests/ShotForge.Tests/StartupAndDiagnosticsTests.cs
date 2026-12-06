using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ShotForge.App.Services;
using ShotForge.App.Settings;
using ShotForge.Core.Hotkeys;
using ShotForge.Core.Settings;

namespace ShotForge.Tests;

public class HotkeyStatusTests
{
    private static Dictionary<string, string> Defaults() => new AppSettings().Hotkeys;

    [Fact]
    public void With_no_failures_every_configured_action_is_working()
    {
        var rows = HotkeyStatus.Build(Defaults(), Array.Empty<HotkeyBindingFailure>());

        Assert.Equal(HotkeyActions.All, rows.Select(r => r.Action).ToList());
        Assert.All(rows, r => Assert.Equal(HotkeyRowState.Working, r.State));
        Assert.Equal("Capturar região", rows[0].Label);
    }

    [Fact]
    public void A_refused_hotkey_is_marked_in_use_and_the_others_stay_working()
    {
        var failures = new[] { new HotkeyBindingFailure(HotkeyActions.Region, "PrintScreen", HotkeyFailure.InUse) };

        var rows = HotkeyStatus.Build(Defaults(), failures);

        HotkeyStatusRow region = rows.Single(r => r.Action == HotkeyActions.Region);
        Assert.Equal(HotkeyRowState.InUse, region.State);
        Assert.True(region.IsProblem);
        Assert.True(region.InvolvesPrintScreen);
        Assert.All(rows.Where(r => r.Action != HotkeyActions.Region), r => Assert.Equal(HotkeyRowState.Working, r.State));
    }

    [Fact]
    public void An_empty_hotkey_is_disabled_not_a_problem()
    {
        var hotkeys = Defaults();
        hotkeys[HotkeyActions.Scrolling] = "";

        HotkeyStatusRow row = HotkeyStatus.Build(hotkeys, Array.Empty<HotkeyBindingFailure>()).Single(r => r.Action == HotkeyActions.Scrolling);

        Assert.Equal(HotkeyRowState.Disabled, row.State);
        Assert.False(row.IsProblem);
    }

    [Fact]
    public void An_invalid_hotkey_is_reported_as_invalid_and_does_not_mention_print_screen()
    {
        var hotkeys = Defaults();
        hotkeys[HotkeyActions.Window] = "Ctrl+Banana";
        var failures = new[] { new HotkeyBindingFailure(HotkeyActions.Window, "Ctrl+Banana", HotkeyFailure.Invalid) };

        HotkeyStatusRow row = HotkeyStatus.Build(hotkeys, failures).Single(r => r.Action == HotkeyActions.Window);

        Assert.Equal(HotkeyRowState.Invalid, row.State);
        Assert.False(row.InvolvesPrintScreen);
    }

    [Fact]
    public void Only_a_failure_that_involves_print_screen_triggers_the_print_screen_help()
    {
        var other = new HotkeyStatusRow(HotkeyActions.Fullscreen, "x", "Ctrl+Shift+2", HotkeyRowState.InUse);
        var combo = new HotkeyStatusRow(HotkeyActions.Scrolling, "x", "Ctrl+Alt+PrintScreen", HotkeyRowState.InUse);
        var working = new HotkeyStatusRow(HotkeyActions.Region, "x", "PrintScreen", HotkeyRowState.Working);

        Assert.False(other.InvolvesPrintScreen);
        Assert.True(combo.InvolvesPrintScreen);
        Assert.False(working.InvolvesPrintScreen); // it works, so there is nothing to explain
    }
}

public class StartupNoticeTests
{
    private static HotkeyBindingFailure Taken(string action = HotkeyActions.Region, string text = "PrintScreen") =>
        new(action, text, HotkeyFailure.InUse);

    [Fact]
    public void The_first_run_always_shows_the_window_even_when_everything_works()
    {
        var settings = new AppSettings { WelcomeShown = false };
        Assert.True(StartupNotice.ShouldShow(settings, Array.Empty<HotkeyBindingFailure>()));
    }

    [Fact]
    public void After_the_first_run_a_clean_start_shows_nothing()
    {
        var settings = new AppSettings { WelcomeShown = true };
        Assert.False(StartupNotice.ShouldShow(settings, Array.Empty<HotkeyBindingFailure>()));
    }

    [Fact]
    public void A_new_failure_is_shown_once_and_then_stays_quiet_at_later_starts()
    {
        var settings = new AppSettings { WelcomeShown = true };
        HotkeyBindingFailure[] failures = { Taken() };

        Assert.True(StartupNotice.ShouldShow(settings, failures));

        StartupNotice.Acknowledge(settings, failures);

        Assert.False(StartupNotice.ShouldShow(settings, failures)); // same conflict at the next Windows login
    }

    [Fact]
    public void A_different_failure_after_an_acknowledged_one_is_shown_again()
    {
        var settings = new AppSettings { WelcomeShown = true };
        StartupNotice.Acknowledge(settings, new[] { Taken() });

        Assert.True(StartupNotice.ShouldShow(settings, new[] { Taken(), Taken(HotkeyActions.GrabText, "Ctrl+PrintScreen") }));
        Assert.True(StartupNotice.ShouldShow(settings, new[] { Taken(text: "F9") }));
    }

    [Fact]
    public void The_signature_does_not_depend_on_the_order_failures_were_reported_in()
    {
        var a = new[] { Taken(HotkeyActions.Region), Taken(HotkeyActions.GrabText, "X") };
        var b = new[] { Taken(HotkeyActions.GrabText, "X"), Taken(HotkeyActions.Region) };
        Assert.Equal(StartupNotice.Signature(a), StartupNotice.Signature(b));
    }

    [Fact]
    public void Acknowledging_a_clean_start_clears_the_remembered_problems()
    {
        var settings = new AppSettings { WelcomeShown = true, AcknowledgedHotkeyProblems = "Region=PrintScreen:InUse" };
        StartupNotice.Acknowledge(settings, Array.Empty<HotkeyBindingFailure>());
        Assert.Equal("", settings.AcknowledgedHotkeyProblems);
    }

    [Fact]
    public void The_new_settings_fields_survive_a_save_and_load()
    {
        string path = Path.Combine(Path.GetTempPath(), $"settings-{Guid.NewGuid():N}.json");
        try
        {
            var settings = new AppSettings();
            StartupNotice.Acknowledge(settings, new[] { Taken() });
            settings.Save(path);

            AppSettings loaded = AppSettings.Load(path);

            Assert.True(loaded.WelcomeShown);
            Assert.Equal("Region=PrintScreen:InUse", loaded.AcknowledgedHotkeyProblems);
        }
        finally { File.Delete(path); }
    }
}

public class DiagnosticsTests
{
    private static HotkeyStatusRow[] Rows() => new[]
    {
        new HotkeyStatusRow(HotkeyActions.Region, "Capturar região", "PrintScreen", HotkeyRowState.InUse),
        new HotkeyStatusRow(HotkeyActions.Fullscreen, "Capturar tela cheia", "Ctrl+Shift+2", HotkeyRowState.Working),
        new HotkeyStatusRow(HotkeyActions.Window, "Capturar janela", "", HotkeyRowState.Disabled),
    };

    private static string Report(LibraryCheck? library = null, CaptureCheck? capture = null, string errorLog = "") =>
        DiagnosticsReport.Build(
            version: "1.0.1", osDescription: "Microsoft Windows 11 (build 26100)", runtime: ".NET 8.0.33, x64",
            displays: "área virtual 1920x1080", library: library ?? new LibraryCheck(@"C:\Pictures\ShotForge", true, true, 12, null),
            settingsPath: @"C:\Users\x\AppData\Roaming\ShotForge\settings.json", settingsExist: true,
            hotkeys: Rows(), printScreenSetting: "LIGADA (o Windows pode tratar o Print Screen sozinho)",
            capture: capture ?? new CaptureCheck(true, "200x200 px capturados em 4 ms"),
            clipboard: "Estado: livre agora\nGerenciadores de área de transferência em execução: Ditto",
            ocrLanguages: "pt-BR, en-US", ocrConfigured: "", errorLogTail: errorLog);

    [Fact]
    public void The_report_names_every_hotkey_with_a_plain_verdict()
    {
        string report = Report();

        Assert.Contains("Capturar região", report);
        Assert.Contains("EM USO POR OUTRO PROGRAMA", report);
        Assert.Contains("FUNCIONANDO", report);
        Assert.Contains("sem atalho", report);
        Assert.Contains("Usar o botão Print Screen para abrir a captura de tela", report);
        Assert.Contains("LIGADA", report);
        Assert.Contains("== Área de transferência ==", report);
        Assert.Contains("Ditto", report);
    }

    [Fact]
    public void A_healthy_report_says_so_in_each_section()
    {
        string report = Report();

        Assert.Contains("ShotForge 1.0.1", report);
        Assert.Contains("gravável: sim", report);
        Assert.Contains("Teste de captura da tela: OK", report);
        Assert.Contains("pt-BR, en-US", report);
        Assert.Contains("(vazio — nenhum erro registrado)", report);
    }

    [Fact]
    public void Faults_are_unmissable_in_the_report()
    {
        string report = Report(
            library: new LibraryCheck(@"Z:\Pictures\ShotForge", false, false, 0, "O dispositivo não está pronto."),
            capture: new CaptureCheck(false, "Win32Exception: Acesso negado"),
            errorLog: "[2026-11-15 10:00:00] Captura de região\nSystem.Exception: boom");

        Assert.Contains("gravável: NÃO", report);
        Assert.Contains("ERRO: O dispositivo não está pronto.", report);
        Assert.Contains("Teste de captura da tela: FALHOU — Win32Exception: Acesso negado", report);
        Assert.Contains("System.Exception: boom", report);
    }

    [Fact]
    public void The_report_never_contains_capture_contents_only_paths_and_counts()
    {
        string report = Report();
        Assert.DoesNotContain("base64", report, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("arquivos: 12", report); // a count, not names
    }

    [Fact]
    public void A_writable_folder_is_reported_writable_and_the_probe_file_is_removed()
    {
        string folder = Path.Combine(Path.GetTempPath(), $"lib-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "a.png"), new byte[] { 1 });
            File.WriteAllBytes(Path.Combine(folder, "b.shotx"), new byte[] { 1 });
            File.WriteAllBytes(Path.Combine(folder, "notes.txt"), new byte[] { 1 });

            LibraryCheck check = DiagnosticsReport.CheckLibrary(folder);

            Assert.True(check.Exists);
            Assert.True(check.Writable);
            Assert.Equal(2, check.FileCount);
            Assert.Null(check.Error);
            Assert.Equal(3, Directory.GetFiles(folder).Length); // no leftover probe file
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void A_missing_folder_is_created_by_the_check_just_like_the_app_would()
    {
        string folder = Path.Combine(Path.GetTempPath(), $"lib-{Guid.NewGuid():N}", "nested");
        try
        {
            LibraryCheck check = DiagnosticsReport.CheckLibrary(folder);

            Assert.False(check.Exists);   // it did not exist before the check...
            Assert.True(check.Writable);  // ...but it can be created and written to
            Assert.True(Directory.Exists(folder));
        }
        finally { Directory.Delete(Path.GetDirectoryName(folder)!, recursive: true); }
    }

    [Fact]
    public void A_folder_path_that_runs_through_a_file_is_reported_as_not_writable_with_the_reason()
    {
        string file = Path.Combine(Path.GetTempPath(), $"notadir-{Guid.NewGuid():N}.txt");
        try
        {
            File.WriteAllText(file, "x");

            LibraryCheck check = DiagnosticsReport.CheckLibrary(Path.Combine(file, "ShotForge"));

            Assert.False(check.Writable);
            Assert.False(string.IsNullOrWhiteSpace(check.Error));
        }
        finally { File.Delete(file); }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void An_empty_folder_setting_is_called_out_instead_of_silently_using_the_working_directory(string folder)
    {
        LibraryCheck check = DiagnosticsReport.CheckLibrary(folder);

        Assert.False(check.Writable);
        Assert.Contains("vazio", check.Error);
    }
}

/// <summary>Opens the real windows off-screen on the shared UI thread. Joins the clipboard collection because one test clicks "Copiar relatório".</summary>
[Collection(ClipboardCollection.Name)]
public class StatusWindowTests
{
    private static bool? ShowAndScript(Window window, Action<Window> script)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20000;
        window.Top = -20000;
        window.ShowInTaskbar = false;
        window.Topmost = false;

        Exception? failure = null;
        window.Loaded += (_, _) => window.Dispatcher.BeginInvoke(() =>
        {
            try { script(window); }
            catch (Exception ex) { failure = ex; }
            finally { if (window.IsVisible) window.Close(); }
        }, DispatcherPriority.Background);

        bool? result = window.ShowDialog();
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        return result;
    }

    private static string AllText(Window w) =>
        string.Join("\n", WpfHost.Descendants<TextBlock>(w).Select(t => t.Text + string.Concat(t.Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text))));

    private static HotkeyStatusRow[] Healthy() => HotkeyStatus.Build(new AppSettings().Hotkeys, Array.Empty<HotkeyBindingFailure>()).ToArray();

    [Fact]
    public void A_healthy_start_lists_every_hotkey_and_shows_no_warning()
    {
        string text = "";
        bool problemVisible = true;

        WpfHost.Run(() =>
        {
            var window = new StartupStatusWindow(Healthy());
            ShowAndScript(window, w =>
            {
                text = AllText(w);
                problemVisible = ((Border)w.FindName("ProblemPanel")).Visibility == Visibility.Visible;
            });
        });

        Assert.False(problemVisible);
        Assert.Contains("O ShotForge está em execução", text);
        Assert.Contains("bandeja do sistema", text);
        foreach (string action in HotkeyActions.All)
            Assert.Contains(HotkeyActions.Label(action), text);
        Assert.Contains("PrintScreen", text);
    }

    [Fact]
    public void A_print_screen_conflict_shows_the_warning_the_windows_hint_and_the_settings_shortcut()
    {
        var failures = new[] { new HotkeyBindingFailure(HotkeyActions.Region, "PrintScreen", HotkeyFailure.InUse) };
        string heading = "", text = "";
        Visibility help = Visibility.Collapsed, windowsButton = Visibility.Collapsed, panel = Visibility.Collapsed;

        WpfHost.Run(() =>
        {
            var window = new StartupStatusWindow(HotkeyStatus.Build(new AppSettings().Hotkeys, failures));
            ShowAndScript(window, w =>
            {
                heading = ((TextBlock)w.FindName("Heading")).Text;
                text = AllText(w);
                panel = ((Border)w.FindName("ProblemPanel")).Visibility;
                help = ((TextBlock)w.FindName("PrintScreenHelp")).Visibility;
                windowsButton = ((Button)w.FindName("WindowsButton")).Visibility;
            });
        });

        Assert.Contains("alguns atalhos não funcionam", heading);
        Assert.Equal(Visibility.Visible, panel);
        Assert.Equal(Visibility.Visible, help);
        Assert.Equal(Visibility.Visible, windowsButton);
        Assert.Contains("em uso por outro programa", text);
        Assert.Contains("Usar o botão Print Screen", text);
    }

    [Fact]
    public void A_conflict_on_an_unrelated_hotkey_does_not_show_the_print_screen_hint()
    {
        var failures = new[] { new HotkeyBindingFailure(HotkeyActions.Fullscreen, "Ctrl+Shift+2", HotkeyFailure.InUse) };
        Visibility help = Visibility.Visible, windowsButton = Visibility.Visible, panel = Visibility.Collapsed;

        WpfHost.Run(() =>
        {
            var window = new StartupStatusWindow(HotkeyStatus.Build(new AppSettings().Hotkeys, failures));
            ShowAndScript(window, w =>
            {
                panel = ((Border)w.FindName("ProblemPanel")).Visibility;
                help = ((TextBlock)w.FindName("PrintScreenHelp")).Visibility;
                windowsButton = ((Button)w.FindName("WindowsButton")).Visibility;
            });
        });

        Assert.Equal(Visibility.Visible, panel);
        Assert.NotEqual(Visibility.Visible, help);
        Assert.NotEqual(Visibility.Visible, windowsButton);
    }

    [Fact]
    public void The_settings_button_asks_the_caller_to_open_the_hotkey_settings()
    {
        bool requested = false, closedByDefault = true;

        WpfHost.Run(() =>
        {
            var viaButton = new StartupStatusWindow(Healthy());
            ShowAndScript(viaButton, w => ((Button)w.FindName("SettingsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            requested = viaButton.OpenSettingsRequested;

            var dismissed = new StartupStatusWindow(Healthy());
            ShowAndScript(dismissed, w => { });
            closedByDefault = dismissed.OpenSettingsRequested;
        });

        Assert.True(requested);
        Assert.False(closedByDefault);
    }

    [Fact]
    public void The_diagnostics_window_shows_the_report_and_the_copy_button_always_gives_feedback()
    {
        string report = "", note = "";

        WpfHost.Run(() =>
        {
            var window = new DiagnosticsWindow(new AppSettings { LibraryFolder = Path.Combine(Path.GetTempPath(), $"diag-{Guid.NewGuid():N}") },
                () => HotkeyStatus.Build(new AppSettings().Hotkeys, Array.Empty<HotkeyBindingFailure>()));
            try
            {
                ShowAndScript(window, w =>
                {
                    report = ((TextBox)w.FindName("ReportBox")).Text;
                    foreach (Button b in WpfHost.Descendants<Button>(w).Where(b => b.Content as string == "Copiar relatório"))
                        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    note = ((TextBlock)w.FindName("CopyNote")).Text;
                });
            }
            finally
            {
                string folder = Path.Combine(Path.GetTempPath());
                foreach (string dir in Directory.GetDirectories(folder, "diag-*")) { try { Directory.Delete(dir, true); } catch (IOException) { } }
            }
        });

        Assert.Contains("== Sistema ==", report);
        Assert.Contains("== Atalhos ==", report);
        Assert.Contains("== Capturas ==", report);
        Assert.Contains("Teste de captura da tela:", report);
        // The Windows clipboard is shared with every other program (clipboard history, remote-desktop sync, ...), so whether
        // the copy succeeds is outside this test. What matters is that the user is never left without an answer.
        Assert.True(note == "Copiado." || note.Contains("ocupada"), $"unexpected copy feedback: '{note}'");
    }

    [Fact]
    public void The_test_host_runs_a_plain_application_so_the_real_app_start_up_never_executes_in_tests()
    {
        // Regression: constructing ShotForge.App.App in a test makes WPF run its OnStartup, which creates a tray icon and
        // registers the user's real hotkeys inside the test process.
        Type type = WpfHost.Run(() => Application.Current.GetType());
        Assert.Equal(typeof(Application), type);
    }
}

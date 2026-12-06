using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ShotForge.App.Editor;
using ShotForge.App.Library;
using ShotForge.App.Services;
using ShotForge.Core.Hotkeys;
using ShotForge.Core.Ocr;
using ShotForge.Core.Settings;

namespace ShotForge.Tests;

/// <summary>Serializes every test class that touches the system clipboard (a single shared resource).</summary>
[CollectionDefinition(Name)]
public sealed class ClipboardCollection
{
    public const string Name = "Clipboard";
}

/// <summary>
/// For tests that overwrite the real Windows clipboard. They are reported as Skipped (never as a vacuous pass) unless
/// SHOTFORGE_TEST_CLIPBOARD=1 is set. The tests restore text content, but an image or file list on the clipboard cannot be restored.
/// </summary>
public sealed class DestructiveClipboardFactAttribute : FactAttribute
{
    public DestructiveClipboardFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("SHOTFORGE_TEST_CLIPBOARD") != "1")
            Skip = "Overwrites the real clipboard. Set SHOTFORGE_TEST_CLIPBOARD=1 to run (text is restored; images are not).";
    }
}

/// <summary>
/// Another "program" holding the clipboard open. The constructor returns only after the clipboard is really held: a holder that
/// failed to get in (because a real clipboard manager had it at that instant) would make a "busy" test pass for the wrong reason.
/// </summary>
internal sealed class ClipboardHold : IDisposable
{
    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr h);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();

    private readonly ManualResetEventSlim _release = new();
    private readonly Thread _thread;

    public ClipboardHold(TimeSpan maxHold)
    {
        using var acquired = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            // OpenClipboard and CloseClipboard must run on the same thread, so this thread does both.
            for (int i = 0; i < 200 && !_release.IsSet; i++)
            {
                if (OpenClipboard(IntPtr.Zero))
                {
                    acquired.Set();
                    _release.Wait(maxHold);
                    CloseClipboard();
                    return;
                }
                Thread.Sleep(10);
            }
            acquired.Set(); // gave up; the test below will notice that nothing is held
        }) { IsBackground = true };
        _thread.Start();

        if (!acquired.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("could not take the clipboard to simulate a holder");
    }

    public void Dispose()
    {
        _release.Set();
        _thread.Join();
        _release.Dispose();
    }
}

public class PrintScreenAdvisorTests
{
    private static HotkeyStatusRow Row(string hotkey, HotkeyRowState state = HotkeyRowState.Working) =>
        new(HotkeyActions.Region, "Capturar região", hotkey, state);

    [Theory]
    [InlineData(0, PrintScreenSetting.Off)]
    [InlineData(1, PrintScreenSetting.On)]
    [InlineData(2, PrintScreenSetting.On)]
    public void The_registry_value_maps_to_a_setting(int value, PrintScreenSetting expected) =>
        Assert.Equal(expected, PrintScreenAdvisor.FromRegistryValue(value));

    [Fact]
    public void A_missing_value_is_unset_and_a_value_of_another_type_is_unknown()
    {
        Assert.Equal(PrintScreenSetting.Unset, PrintScreenAdvisor.FromRegistryValue(null));
        Assert.Equal(PrintScreenSetting.Unknown, PrintScreenAdvisor.FromRegistryValue("1"));
    }

    [Theory]
    [InlineData(PrintScreenSetting.On, true)]
    [InlineData(PrintScreenSetting.Unset, true)]
    [InlineData(PrintScreenSetting.Unknown, true)]   // cannot rule it out, so warn
    [InlineData(PrintScreenSetting.Off, false)]
    public void A_bare_print_screen_is_flagged_unless_the_windows_option_is_known_to_be_off(PrintScreenSetting setting, bool expected) =>
        Assert.Equal(expected, PrintScreenAdvisor.MayBeIntercepted(setting, new[] { Row("PrintScreen") }));

    [Theory]
    [InlineData("Ctrl+PrintScreen")]
    [InlineData("Ctrl+Alt+PrintScreen")]
    [InlineData("Ctrl+Shift+2")]
    [InlineData("F9")]
    public void Print_screen_with_a_modifier_and_other_keys_are_not_flagged(string hotkey) =>
        Assert.False(PrintScreenAdvisor.MayBeIntercepted(PrintScreenSetting.On, new[] { Row(hotkey) }));

    [Fact]
    public void A_disabled_action_does_not_trigger_the_advice()
    {
        Assert.False(PrintScreenAdvisor.MayBeIntercepted(PrintScreenSetting.On, new[] { Row("PrintScreen", HotkeyRowState.Disabled) }));
    }

    [Fact]
    public void The_default_hotkeys_trigger_the_advice_only_because_of_the_bare_print_screen()
    {
        var rows = HotkeyStatus.Build(new AppSettings().Hotkeys, Array.Empty<HotkeyBindingFailure>());

        Assert.True(PrintScreenAdvisor.MayBeIntercepted(PrintScreenSetting.Unset, rows));
        Assert.Single(rows, r => r.IsBarePrintScreen);
    }

    [Fact]
    public void The_description_never_claims_more_than_is_known()
    {
        string unset = PrintScreenAdvisor.Describe(PrintScreenSetting.Unset);
        Assert.Contains("pode estar ligada", unset);
        Assert.DoesNotContain("padrão do Windows 11 é SIM", unset);
        Assert.Equal("desligada", PrintScreenAdvisor.Describe(PrintScreenSetting.Off));
    }

    [Fact]
    public void The_print_screen_advice_is_shown_once_even_if_the_welcome_window_was_already_seen()
    {
        // The friend's case: first-run window dismissed in 1.0.1, advice introduced in 1.0.2.
        var settings = new AppSettings { WelcomeShown = true };
        var none = Array.Empty<HotkeyBindingFailure>();

        Assert.True(StartupNotice.ShouldShow(settings, none, printScreenAdvice: true));

        StartupNotice.Acknowledge(settings, none, printScreenAdvice: true);

        Assert.False(StartupNotice.ShouldShow(settings, none, printScreenAdvice: true));
    }

    [Fact]
    public void No_advice_means_no_window_after_the_first_run()
    {
        var settings = new AppSettings { WelcomeShown = true };
        Assert.False(StartupNotice.ShouldShow(settings, Array.Empty<HotkeyBindingFailure>(), printScreenAdvice: false));
    }
}

/// <summary>
/// Real clipboard operations. They replace the clipboard text for a moment, so each test saves and restores it, and skips
/// itself when the clipboard holds something other than text (an image or files cannot be restored faithfully).
/// </summary>
#pragma warning disable xUnit1031 // the waits are deliberate: the tasks stand in for OTHER programs holding the clipboard
/// <summary>Tests that use the one real system clipboard must not run in parallel with each other: see <see cref="ClipboardCollection"/>.</summary>
[Collection(ClipboardCollection.Name)]
public class ClipboardHelperTests
{
    private const uint CF_UNICODETEXT = 13;
    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr h);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();

    /// <summary>Runs <paramref name="body"/> on the shared UI thread with the clipboard text preserved. False if it had to skip.</summary>
    private static bool WithSavedClipboard(Action body)
    {
        return WpfHost.Run(() =>
        {
            string? saved;
            try
            {
                // Protect only REAL non-text content. The format list alone is not enough: remote-desktop and clipboard-sync
                // programs advertise image formats they render on demand, and those can have nothing behind them.
                bool realImage = Clipboard.ContainsImage() && Clipboard.GetImage() is not null;
                if (realImage || Clipboard.ContainsFileDropList()) return false;
                saved = Clipboard.ContainsText() ? Clipboard.GetText() : null;
            }
            catch (COMException) { return false; } // somebody holds the clipboard right now; nothing safe to test

            try { body(); }
            finally
            {
                try { if (saved is not null) ClipboardHelper.TrySetText(saved); else Clipboard.Clear(); }
                catch (COMException) { }
            }
            return true;
        });
    }

    private static string ReadBack()
    {
        for (int i = 0; i < 20; i++)
        {
            try { return Clipboard.GetText(); }
            catch (COMException) { Thread.Sleep(50); }
        }
        return "<unreadable>";
    }

    [DestructiveClipboardFact]
    public void Text_is_copied_and_can_be_read_back_including_unicode_and_newlines()
    {
        string text = "Olá, mundo — 日本語 ✔" + Environment.NewLine + "segunda linha";
        bool ran = WithSavedClipboard(() =>
        {
            Assert.True(ClipboardHelper.TrySetText(text), ClipboardHelper.LastFailure);
            Assert.Null(ClipboardHelper.LastFailure);
            Assert.Equal(text, ReadBack());
        });
        Assert.True(ran, "the clipboard holds non-text data, so the test body did not run");
    }

    [DestructiveClipboardFact]
    public void A_clipboard_manager_that_keeps_opening_the_clipboard_does_not_break_the_copy()
    {
        // Simulates Ditto / Windows clipboard history: a thread that grabs the clipboard for a few ms, over and over.
        string text = "texto com gerenciador de área de transferência";
        using var stop = new CancellationTokenSource();
        var manager = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                if (OpenClipboard(IntPtr.Zero)) { Thread.Sleep(8); CloseClipboard(); }
                Thread.Sleep(3);
            }
        });

        try
        {
            Assert.True(WithSavedClipboard(() =>
            {
                for (int i = 0; i < 15; i++)
                {
                    string value = $"{text} #{i}";
                    Assert.True(ClipboardHelper.TrySetText(value), $"copy #{i} failed: {ClipboardHelper.LastFailure}");
                    Assert.Equal(value, ReadBack());
                }
            }), "the clipboard holds non-text data, so the test body did not run");
        }
        finally { stop.Cancel(); manager.Wait(); }
    }

    [DestructiveClipboardFact]
    public void A_clipboard_held_for_a_while_is_waited_out()
    {
        // The retry window is about two seconds; a 400 ms hold must not turn into a failure.
        Assert.True(WithSavedClipboard(() =>
        {
            // Held for 400 ms from a moment after the copy starts; the helper's retry window (~2 s) must outlast it.
            using var hold = new ClipboardHold(TimeSpan.FromMilliseconds(400));

            Assert.True(ClipboardHelper.TrySetText("depois da espera"), ClipboardHelper.LastFailure);
            Assert.Equal("depois da espera", ReadBack());
        }), "the clipboard holds non-text data, so the test body did not run");
    }

    [Fact]
    public void A_clipboard_that_stays_busy_reports_a_failure_the_user_can_act_on_and_does_not_throw()
    {
        string? failure = null;
        bool copied = true;

        bool heldDuringCopy = false;
        using (new ClipboardHold(TimeSpan.FromSeconds(6)))
        {
            WpfHost.Run(() =>
            {
                copied = ClipboardHelper.TrySetText("nunca chega");
                failure = ClipboardHelper.LastFailure;
                // Look again right after: if the simulated holder is no longer holding, the result above says nothing.
                heldDuringCopy = !ClipboardHelper.Probe().Free;
            });
        }

        Assert.True(heldDuringCopy, "test precondition: the simulated holder let go of the clipboard during the copy");

        Assert.False(copied);
        Assert.NotNull(failure);
        Assert.Contains("ocupada", failure);
        Assert.Contains("texto", failure);
    }

    [Fact]
    public void The_probe_reports_a_free_clipboard_and_a_busy_one()
    {
        ClipboardProbe free = WpfHost.Run(ClipboardHelper.Probe);
        Assert.True(free.Free);

        using (new ClipboardHold(TimeSpan.FromSeconds(4)))
        {
            ClipboardProbe busy = WpfHost.Run(ClipboardHelper.Probe);
            Assert.False(busy.Free);
        }
    }
}

#pragma warning restore xUnit1031

public class RecognizedTextAndLibraryTests
{
    private static bool? ShowAndScript(Window window, Action<Window> script)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20000;
        window.Top = -20000;
        window.ShowInTaskbar = false;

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

    private static OcrResult Sample() =>
        new("texto reconhecido da captura", new[] { new OcrLine("texto reconhecido da captura", new ShotForge.Core.Geometry.RectD(0, 0, 10, 10)) }, "pt-BR");

    [Fact]
    public void When_the_automatic_copy_failed_the_text_window_shows_the_text_and_says_why()
    {
        string text = "", note = "";
        Visibility noteVisibility = Visibility.Collapsed;

        WpfHost.Run(() =>
        {
            var window = new TextResultWindow(Sample(), "Não foi possível copiar o texto: a área de transferência continuou ocupada pelo programa “Ditto”.");
            ShowAndScript(window, w =>
            {
                text = ((TextBox)w.FindName("ResultBox")).Text;
                var noteBlock = (TextBlock)w.FindName("NoteText");
                note = noteBlock.Text;
                noteVisibility = noteBlock.Visibility;
            });
        });

        Assert.Equal("texto reconhecido da captura", text);
        Assert.Equal(Visibility.Visible, noteVisibility);
        Assert.Contains("Ditto", note);
        Assert.Contains("Copiar tudo", note);
    }

    [Fact]
    public void Without_a_failure_the_text_window_shows_no_warning()
    {
        Visibility noteVisibility = Visibility.Visible;

        WpfHost.Run(() =>
        {
            ShowAndScript(new TextResultWindow(Sample()), w => noteVisibility = ((TextBlock)w.FindName("NoteText")).Visibility);
        });

        Assert.Equal(Visibility.Collapsed, noteVisibility);
    }

    [Fact]
    public void An_empty_library_shows_its_hint_the_first_time_it_opens()
    {
        // Regression: an empty library compared equal to the empty list shown at first open, so the hint never appeared.
        string folder = Path.Combine(Path.GetTempPath(), $"lib-{Guid.NewGuid():N}");
        Visibility hint = Visibility.Collapsed;
        string hintText = "";
        try
        {
            WpfHost.Run(() =>
            {
                var window = new LibraryWindow(new LibraryStore(folder), _ => { });
                ShowAndScript(window, w =>
                {
                    var block = (TextBlock)w.FindName("EmptyText");
                    hint = block.Visibility;
                    hintText = block.Text;
                });
            });
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

        Assert.Equal(Visibility.Visible, hint);
        Assert.Contains("Nenhuma captura ainda", hintText);
    }

    [Fact]
    public void A_library_with_a_capture_hides_the_hint()
    {
        string folder = Path.Combine(Path.GetTempPath(), $"lib-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "Captura teste.png"), new byte[] { 0 });
        Visibility hint = Visibility.Visible;
        try
        {
            WpfHost.Run(() =>
            {
                var window = new LibraryWindow(new LibraryStore(folder), _ => { });
                ShowAndScript(window, w => hint = ((TextBlock)w.FindName("EmptyText")).Visibility);
            });
        }
        finally { Directory.Delete(folder, true); }

        Assert.Equal(Visibility.Collapsed, hint);
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ShotForge.App.Settings;
using ShotForge.Core.Hotkeys;
using ShotForge.Core.Settings;

namespace ShotForge.Tests;

public class HotkeyRecorderTests
{
    [Fact]
    public void Plain_tab_is_left_to_the_control_so_the_dialog_is_not_a_keyboard_trap()
    {
        Assert.Equal(RecorderKind.PassThrough, HotkeyRecorder.Interpret(ModifierKeys.None, Key.Tab).Kind);
    }

    [Fact]
    public void Escape_cancels_and_backspace_or_delete_clears()
    {
        Assert.Equal(RecorderKind.Cancel, HotkeyRecorder.Interpret(ModifierKeys.None, Key.Escape).Kind);
        Assert.Equal(RecorderKind.Clear, HotkeyRecorder.Interpret(ModifierKeys.None, Key.Back).Kind);
        Assert.Equal(RecorderKind.Clear, HotkeyRecorder.Interpret(ModifierKeys.None, Key.Delete).Kind);
    }

    [Fact]
    public void With_a_modifier_held_those_same_keys_are_part_of_the_combination()
    {
        RecorderResult escape = HotkeyRecorder.Interpret(ModifierKeys.Control, Key.Escape);
        RecorderResult tab = HotkeyRecorder.Interpret(ModifierKeys.Control | ModifierKeys.Alt, Key.Tab);
        RecorderResult back = HotkeyRecorder.Interpret(ModifierKeys.Control, Key.Back);

        Assert.Equal(RecorderKind.Record, escape.Kind);
        Assert.Equal("Ctrl+Escape", escape.Gesture.ToString());
        Assert.Equal("Ctrl+Alt+Tab", tab.Gesture.ToString());
        Assert.Equal("Ctrl+Backspace".Replace("Backspace", "Back"), back.Gesture.ToString());
    }

    [Fact]
    public void A_complete_combination_is_recorded()
    {
        RecorderResult result = HotkeyRecorder.Interpret(ModifierKeys.Control | ModifierKeys.Shift, Key.D4);
        Assert.Equal(RecorderKind.Record, result.Kind);
        Assert.Equal("Ctrl+Shift+4", result.Gesture.ToString());
    }

    [Fact]
    public void Only_modifiers_down_gives_a_preview_not_a_hotkey()
    {
        RecorderResult result = HotkeyRecorder.Interpret(ModifierKeys.Control | ModifierKeys.Shift, Key.LeftShift);
        Assert.Equal(RecorderKind.ModifiersOnly, result.Kind);
        Assert.Equal("Ctrl+Shift+", result.Preview);
    }

    [Fact]
    public void A_function_key_alone_is_a_valid_recording()
    {
        RecorderResult result = HotkeyRecorder.Interpret(ModifierKeys.None, Key.F9);
        Assert.Equal(RecorderKind.Record, result.Kind);
        Assert.Equal("F9", result.Gesture.ToString());
    }
}

/// <summary>Drives the real settings window (off-screen, on a dedicated UI thread) without sending any keys to the desktop.</summary>
public class SettingsWindowTests
{
    private static SettingsWindow Create(
        IReadOnlyDictionary<string, string> current,
        Func<IReadOnlyDictionary<string, string>, IReadOnlyList<HotkeyBindingFailure>> apply)
    {
        var window = new SettingsWindow(current, apply)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000,
            Top = -20000,
            ShowInTaskbar = false,
        };
        return window;
    }

    /// <summary>Shows the window as a dialog, runs <paramref name="script"/> once it is loaded, and returns the dialog result.</summary>
    private static bool? ShowAndScript(SettingsWindow window, Action<SettingsWindow> script)
    {
        Exception? failure = null;

        window.Loaded += (_, _) => window.Dispatcher.BeginInvoke(() =>
        {
            try { script(window); }
            catch (Exception ex) { failure = ex; } // an assertion failing on the UI thread must fail the test, not crash the host
            finally { if (window.IsVisible) window.Close(); } // never leave a modal loop running if the script ended early
        }, DispatcherPriority.Background);

        bool? result = window.ShowDialog();
        if (failure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        return result;
    }

    private static Button SaveButton(SettingsWindow w) => (Button)w.FindName("SaveButton");

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static List<Button> ButtonsLabelled(SettingsWindow w, string text) =>
        WpfHost.Descendants<Button>(w).Where(b => b.Content as string == text).ToList();

    private static List<string> VisibleErrors(SettingsWindow w) =>
        WpfHost.Descendants<TextBlock>((DependencyObject)w.FindName("Rows"))
            .Where(t => t.Visibility == Visibility.Visible && t.Foreground is System.Windows.Media.SolidColorBrush)
            .Select(t => t.Text).ToList();

    private static IReadOnlyList<HotkeyBindingFailure> Accept(IReadOnlyDictionary<string, string> _) => Array.Empty<HotkeyBindingFailure>();

    [Fact]
    public void Saving_unchanged_settings_applies_them_and_closes_with_ok()
    {
        var defaults = new AppSettings().Hotkeys;
        IReadOnlyDictionary<string, string>? applied = null;

        (bool? result, IReadOnlyDictionary<string, string>? saved) = WpfHost.Run(() =>
        {
            SettingsWindow window = Create(defaults, map => { applied = map; return Array.Empty<HotkeyBindingFailure>(); });
            bool? dialog = ShowAndScript(window, w => Click(SaveButton(w)));
            return (dialog, window.Result);
        });

        Assert.True(result);
        Assert.Equal(defaults, applied);
        Assert.Equal(defaults, saved);
    }

    [Fact]
    public void Remove_clears_one_action_and_it_is_saved_as_no_hotkey()
    {
        var defaults = new AppSettings().Hotkeys;
        IReadOnlyDictionary<string, string>? applied = null;

        WpfHost.Run(() =>
        {
            SettingsWindow window = Create(defaults, map => { applied = map; return Array.Empty<HotkeyBindingFailure>(); });
            ShowAndScript(window, w =>
            {
                // Rows are in HotkeyActions.All order; the second "Remover" belongs to Fullscreen.
                Click(ButtonsLabelled(w, "Remover")[1]);
                Assert.True(SaveButton(w).IsEnabled);
                Click(SaveButton(w));
            });
        });

        Assert.NotNull(applied);
        Assert.Equal("", applied![HotkeyActions.Fullscreen]);
        Assert.Equal(defaults[HotkeyActions.Region], applied[HotkeyActions.Region]);
    }

    [Fact]
    public void Default_button_restores_just_that_actions_default()
    {
        var custom = new AppSettings().Hotkeys;
        custom[HotkeyActions.Window] = "Ctrl+Alt+W";
        IReadOnlyDictionary<string, string>? applied = null;

        WpfHost.Run(() =>
        {
            SettingsWindow window = Create(custom, map => { applied = map; return Array.Empty<HotkeyBindingFailure>(); });
            ShowAndScript(window, w =>
            {
                Click(ButtonsLabelled(w, "Padrão")[2]); // third row = Window
                Click(SaveButton(w));
            });
        });

        Assert.Equal(new AppSettings().Hotkeys[HotkeyActions.Window], applied![HotkeyActions.Window]);
    }

    [Fact]
    public void Restore_all_defaults_resets_every_action()
    {
        var custom = new AppSettings().Hotkeys.ToDictionary(kv => kv.Key, _ => "");
        IReadOnlyDictionary<string, string>? applied = null;

        WpfHost.Run(() =>
        {
            SettingsWindow window = Create(custom, map => { applied = map; return Array.Empty<HotkeyBindingFailure>(); });
            ShowAndScript(window, w =>
            {
                Click(ButtonsLabelled(w, "Restaurar padrões").Single());
                Click(SaveButton(w));
            });
        });

        Assert.Equal(new AppSettings().Hotkeys, applied);
    }

    [Fact]
    public void A_combination_taken_by_another_program_keeps_the_window_open_and_explains_which_one()
    {
        var defaults = new AppSettings().Hotkeys;
        int calls = 0;
        List<string> errors = new();
        string status = "";
        bool? stillOpenResult = null;

        WpfHost.Run(() =>
        {
            SettingsWindow window = Create(defaults, map =>
            {
                calls++;
                return new[] { new HotkeyBindingFailure(HotkeyActions.Scrolling, map[HotkeyActions.Scrolling], HotkeyFailure.InUse) };
            });

            stillOpenResult = ShowAndScript(window, w =>
            {
                Click(SaveButton(w));
                Assert.True(w.IsVisible, "the window closed even though Windows refused a hotkey");
                errors = VisibleErrors(w);
                status = ((TextBlock)w.FindName("StatusText")).Text;
                Assert.True(SaveButton(w).IsEnabled); // the user can fix it and try again
            });
        });

        Assert.Equal(1, calls);
        Assert.Contains(errors, e => e.Contains("já está em uso") && e.Contains(defaults[HotkeyActions.Scrolling]));
        Assert.Contains("Nada foi alterado", status);
        Assert.NotEqual(true, stillOpenResult); // closed by the script, not by a successful save
    }

    [Fact]
    public void Duplicate_hotkeys_disable_save_and_never_reach_the_registration_step()
    {
        var duplicate = new AppSettings().Hotkeys;
        duplicate[HotkeyActions.Fullscreen] = duplicate[HotkeyActions.Region];
        int calls = 0;
        bool saveEnabled = true;
        List<string> errors = new();

        WpfHost.Run(() =>
        {
            SettingsWindow window = Create(duplicate, map => { calls++; return Array.Empty<HotkeyBindingFailure>(); });
            ShowAndScript(window, w =>
            {
                saveEnabled = SaveButton(w).IsEnabled;
                errors = VisibleErrors(w);
                Click(SaveButton(w)); // a disabled button must not run the handler
            });
        });

        Assert.False(saveEnabled);
        Assert.Contains(errors, e => e.Contains("já é usado"));
        Assert.Equal(0, calls);
    }

    [Fact]
    public void Cancel_closes_without_applying_anything()
    {
        int calls = 0;
        bool? result = null;
        IReadOnlyDictionary<string, string>? saved = null;

        WpfHost.Run(() =>
        {
            SettingsWindow window = Create(new AppSettings().Hotkeys, map => { calls++; return Array.Empty<HotkeyBindingFailure>(); });
            result = ShowAndScript(window, w => Click(ButtonsLabelled(w, "Cancelar").Single()));
            saved = window.Result;
        });

        Assert.NotEqual(true, result);
        Assert.Equal(0, calls);
        Assert.Null(saved);
    }

    [Fact]
    public void An_action_missing_from_the_current_settings_shows_as_having_no_hotkey()
    {
        var partial = new Dictionary<string, string> { [HotkeyActions.Region] = "Ctrl+Alt+R" };
        IReadOnlyDictionary<string, string>? applied = null;

        WpfHost.Run(() =>
        {
            SettingsWindow window = Create(partial, map => { applied = map; return Array.Empty<HotkeyBindingFailure>(); });
            ShowAndScript(window, w => Click(SaveButton(w)));
        });

        Assert.Equal(HotkeyActions.All.Count, applied!.Count);
        Assert.Equal("Ctrl+Alt+R", applied[HotkeyActions.Region]);
        Assert.Equal("", applied[HotkeyActions.GrabText]);
    }
}

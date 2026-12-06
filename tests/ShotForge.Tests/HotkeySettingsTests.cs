using System.Windows.Input;
using ShotForge.Core.Hotkeys;
using ShotForge.Core.Settings;

namespace ShotForge.Tests;

public class HotkeyFormattingTests
{
    [Theory]
    [InlineData("Ctrl+Shift+1")]
    [InlineData("Alt+F9")]
    [InlineData("Ctrl+PrintScreen")]
    [InlineData("Ctrl+Alt+PageDown")]
    [InlineData("Ctrl+NumPad5")]
    [InlineData("Ctrl+Alt+Enter")]
    [InlineData("Shift+Win+S")] // canonical order is Ctrl, Alt, Shift, Win
    [InlineData("F12")]
    public void Canonical_text_survives_a_parse_and_format_round_trip(string text)
    {
        Assert.True(HotkeyGesture.TryParse(text, out HotkeyGesture gesture));
        Assert.Equal(text, gesture.ToString());
        Assert.True(HotkeyGesture.TryParse(gesture.ToString(), out HotkeyGesture again));
        Assert.Equal(gesture, again);
    }

    [Fact]
    public void Formatting_uses_a_fixed_modifier_order_whatever_order_was_typed()
    {
        Assert.True(HotkeyGesture.TryParse("shift + win + CTRL + a", out HotkeyGesture gesture));
        Assert.Equal("Ctrl+Shift+Win+A", gesture.ToString());
    }

    [Fact]
    public void A_key_event_with_modifiers_becomes_a_gesture()
    {
        Assert.True(HotkeyGesture.TryFromKeyEvent(ModifierKeys.Control | ModifierKeys.Shift, Key.D1, out HotkeyGesture gesture));
        Assert.Equal("Ctrl+Shift+1", gesture.ToString());
    }

    [Theory]
    [InlineData(Key.LeftCtrl)]
    [InlineData(Key.RightShift)]
    [InlineData(Key.LWin)]
    [InlineData(Key.System)]
    [InlineData(Key.None)]
    public void A_bare_modifier_key_is_not_a_complete_gesture(Key key)
    {
        Assert.False(HotkeyGesture.TryFromKeyEvent(ModifierKeys.Control, key, out _));
    }

    [Fact]
    public void Modifier_preview_text_ends_with_a_plus_so_the_user_sees_what_is_still_missing()
    {
        Assert.Equal("Ctrl+Alt+", HotkeyGesture.FormatModifiers(ModifierKeys.Control | ModifierKeys.Alt));
        Assert.Equal("", HotkeyGesture.FormatModifiers(ModifierKeys.None));
    }
}

public class HotkeyValidatorTests
{
    private static Dictionary<string, string> Defaults() => new AppSettings().Hotkeys;

    [Fact]
    public void The_default_hotkeys_are_valid()
    {
        Assert.Empty(HotkeyValidator.Validate(Defaults()));
    }

    [Fact]
    public void The_defaults_are_the_ones_the_user_chose()
    {
        Dictionary<string, string> defaults = Defaults();

        Assert.Equal("PrintScreen", defaults[HotkeyActions.Region]);
        Assert.Equal("Ctrl+Shift+2", defaults[HotkeyActions.Fullscreen]);
        Assert.Equal("Ctrl+Shift+3", defaults[HotkeyActions.Window]);
        Assert.Equal("Ctrl+Alt+PrintScreen", defaults[HotkeyActions.Scrolling]);
        Assert.Equal("Ctrl+PrintScreen", defaults[HotkeyActions.GrabText]);
    }

    [Fact]
    public void Every_default_is_written_in_canonical_form_so_the_settings_window_shows_it_unchanged()
    {
        foreach ((string action, string text) in Defaults())
        {
            Assert.True(HotkeyGesture.TryParse(text, out HotkeyGesture gesture), $"{action}: {text}");
            Assert.Equal(text, gesture.ToString());
        }
    }

    [Theory]
    [InlineData("A")]
    [InlineData("5")]
    [InlineData("Shift+A")]
    [InlineData("Shift+Space")]
    public void A_key_that_would_break_typing_is_rejected(string text)
    {
        var hotkeys = Defaults();
        hotkeys[HotkeyActions.Region] = text;

        HotkeyProblem problem = Assert.Single(HotkeyValidator.Validate(hotkeys));
        Assert.Equal(HotkeyActions.Region, problem.Action);
        Assert.Contains("Ctrl", problem.Message);
    }

    [Theory]
    [InlineData("F9")]
    [InlineData("PrintScreen")]
    [InlineData("Shift+F9")]
    [InlineData("Ctrl+A")]
    public void Standalone_keys_and_command_combinations_are_accepted(string text)
    {
        var hotkeys = Defaults();
        hotkeys[HotkeyActions.Region] = text;
        Assert.Empty(HotkeyValidator.Validate(hotkeys));
    }

    [Fact]
    public void Unreadable_text_is_reported_for_that_action_only()
    {
        var hotkeys = Defaults();
        hotkeys[HotkeyActions.Window] = "Ctrl+Banana";

        HotkeyProblem problem = Assert.Single(HotkeyValidator.Validate(hotkeys));
        Assert.Equal(HotkeyActions.Window, problem.Action);
        Assert.Contains("Ctrl+Banana", problem.Message);
    }

    [Fact]
    public void An_empty_hotkey_means_the_action_has_none_and_is_not_an_error()
    {
        var hotkeys = Defaults();
        hotkeys[HotkeyActions.Scrolling] = "";
        Assert.Empty(HotkeyValidator.Validate(hotkeys));
    }

    [Fact]
    public void The_same_combination_on_two_actions_flags_the_second_and_names_the_first()
    {
        var hotkeys = Defaults();
        hotkeys[HotkeyActions.Fullscreen] = hotkeys[HotkeyActions.Region];

        HotkeyProblem problem = Assert.Single(HotkeyValidator.Validate(hotkeys));
        Assert.Equal(HotkeyActions.Fullscreen, problem.Action);
        Assert.Contains(HotkeyActions.Label(HotkeyActions.Region), problem.Message);
    }

    [Fact]
    public void Two_spellings_of_one_combination_are_still_a_duplicate()
    {
        var hotkeys = Defaults();
        hotkeys[HotkeyActions.Region] = "Ctrl+Shift+7";
        hotkeys[HotkeyActions.Fullscreen] = "shift + control + 7";

        Assert.Single(HotkeyValidator.Validate(hotkeys));
    }
}

/// <summary>
/// Exercises real RegisterHotKey calls. Combinations use Ctrl+Alt+Shift+F13..F20, which no keyboard has,
/// so they cannot collide with anything the user is running.
/// </summary>
public class HotkeyBindingsTests
{
    private const string A1 = "Ctrl+Alt+Shift+F13";
    private const string A2 = "Ctrl+Alt+Shift+F14";
    private const string New1 = "Ctrl+Alt+Shift+F15";
    private const string New2 = "Ctrl+Alt+Shift+F16";

    private static IReadOnlyDictionary<string, Action> Actions() => new Dictionary<string, Action>
    {
        [HotkeyActions.Region] = () => { },
        [HotkeyActions.Fullscreen] = () => { },
    };

    private static Dictionary<string, string> Map(string region, string fullscreen) => new()
    {
        [HotkeyActions.Region] = region,
        [HotkeyActions.Fullscreen] = fullscreen,
    };

    /// <summary>True if the combination is currently free system-wide (registers it, then releases it).</summary>
    private static bool IsFree(string text)
    {
        using var probe = new HotkeyManager();
        Assert.True(HotkeyGesture.TryParse(text, out HotkeyGesture gesture));
        int? id = probe.Register(gesture, () => { });
        if (id is int registered) probe.Unregister(registered);
        return id is not null;
    }

    [Fact]
    public void Apply_registers_every_valid_hotkey_and_holds_it_until_replaced()
    {
        StaRunner.Run(() =>
        {
            using var manager = new HotkeyManager();
            var bindings = new HotkeyBindings(manager, Actions());

            Assert.Empty(bindings.Apply(Map(A1, A2)));

            Assert.False(IsFree(A1));
            Assert.False(IsFree(A2));
            Assert.Equal(A1, bindings.Active[HotkeyActions.Region]);
        });
    }

    [Fact]
    public void Replacing_releases_the_old_combinations_and_takes_the_new_ones()
    {
        StaRunner.Run(() =>
        {
            using var manager = new HotkeyManager();
            var bindings = new HotkeyBindings(manager, Actions());
            bindings.Apply(Map(A1, A2));

            Assert.Empty(bindings.TryReplace(Map(New1, New2)));

            Assert.True(IsFree(A1));
            Assert.True(IsFree(A2));
            Assert.False(IsFree(New1));
            Assert.False(IsFree(New2));
        });
    }

    [Fact]
    public void A_combination_owned_by_another_program_is_reported_and_the_previous_set_is_restored()
    {
        StaRunner.Run(() =>
        {
            using var manager = new HotkeyManager();
            using var otherProgram = new HotkeyManager();
            Assert.True(HotkeyGesture.TryParse(New2, out HotkeyGesture taken));
            Assert.NotNull(otherProgram.Register(taken, () => { }));

            var bindings = new HotkeyBindings(manager, Actions());
            bindings.Apply(Map(A1, A2));

            IReadOnlyList<HotkeyBindingFailure> failures = bindings.TryReplace(Map(New1, New2));

            HotkeyBindingFailure failure = Assert.Single(failures);
            Assert.Equal(HotkeyActions.Fullscreen, failure.Action);
            Assert.Equal(HotkeyFailure.InUse, failure.Reason);

            // Rolled back: the old combinations work again and the half-registered new one was released.
            Assert.False(IsFree(A1));
            Assert.False(IsFree(A2));
            Assert.True(IsFree(New1));
            Assert.Equal(A1, bindings.Active[HotkeyActions.Region]);
            Assert.Equal(A2, bindings.Active[HotkeyActions.Fullscreen]);
        });
    }

    [Fact]
    public void Unreadable_text_is_reported_as_invalid_and_does_not_block_the_other_actions()
    {
        StaRunner.Run(() =>
        {
            using var manager = new HotkeyManager();
            var bindings = new HotkeyBindings(manager, Actions());

            IReadOnlyList<HotkeyBindingFailure> failures = bindings.Apply(Map("Ctrl+Banana", A2));

            HotkeyBindingFailure failure = Assert.Single(failures);
            Assert.Equal(HotkeyFailure.Invalid, failure.Reason);
            Assert.False(IsFree(A2)); // the valid one is still registered
        });
    }

    [Fact]
    public void An_empty_hotkey_disables_that_action_without_an_error()
    {
        StaRunner.Run(() =>
        {
            using var manager = new HotkeyManager();
            var bindings = new HotkeyBindings(manager, Actions());

            Assert.Empty(bindings.Apply(Map("", A2)));
            Assert.False(bindings.Active.ContainsKey(HotkeyActions.Region));
            Assert.True(bindings.Active.ContainsKey(HotkeyActions.Fullscreen));
        });
    }

    [Fact]
    public void Suspend_frees_every_combination_and_resume_takes_them_back()
    {
        StaRunner.Run(() =>
        {
            using var manager = new HotkeyManager();
            var bindings = new HotkeyBindings(manager, Actions());
            bindings.Apply(Map(A1, A2));

            bindings.Suspend();
            Assert.True(bindings.IsSuspended);
            Assert.True(IsFree(A1));
            Assert.True(IsFree(A2));

            bindings.Resume();
            Assert.False(bindings.IsSuspended);
            Assert.False(IsFree(A1));
            Assert.False(IsFree(A2));
        });
    }

    [Fact]
    public void Resume_without_a_suspend_changes_nothing()
    {
        StaRunner.Run(() =>
        {
            using var manager = new HotkeyManager();
            var bindings = new HotkeyBindings(manager, Actions());
            bindings.Apply(Map(A1, A2));

            bindings.Resume();

            Assert.Equal(A1, bindings.Active[HotkeyActions.Region]);
            Assert.False(IsFree(A1));
        });
    }

    [Fact]
    public void A_rejected_change_made_while_suspended_still_restores_the_previous_hotkeys()
    {
        StaRunner.Run(() =>
        {
            using var manager = new HotkeyManager();
            using var otherProgram = new HotkeyManager();
            Assert.True(HotkeyGesture.TryParse(New2, out HotkeyGesture taken));
            Assert.NotNull(otherProgram.Register(taken, () => { }));

            var bindings = new HotkeyBindings(manager, Actions());
            bindings.Apply(Map(A1, A2));
            bindings.Suspend(); // the settings window is open

            Assert.Single(bindings.TryReplace(Map(New1, New2))); // the user hits Save with a taken combination

            Assert.Equal(A1, bindings.Active[HotkeyActions.Region]);
            Assert.Equal(A2, bindings.Active[HotkeyActions.Fullscreen]);
            Assert.False(bindings.IsSuspended);
        });
    }

    [Fact]
    public void Cancelling_the_settings_window_brings_the_old_hotkeys_back_through_resume()
    {
        StaRunner.Run(() =>
        {
            using var manager = new HotkeyManager();
            var bindings = new HotkeyBindings(manager, Actions());
            bindings.Apply(Map(A1, A2));

            bindings.Suspend();
            bindings.Resume(); // user pressed Cancel

            Assert.Equal(A1, bindings.Active[HotkeyActions.Region]);
            Assert.Equal(A2, bindings.Active[HotkeyActions.Fullscreen]);
        });
    }

    [Fact]
    public void Disposing_the_manager_releases_every_registration()
    {
        StaRunner.Run(() =>
        {
            var manager = new HotkeyManager();
            new HotkeyBindings(manager, Actions()).Apply(Map(A1, A2));
            manager.Dispose();

            Assert.True(IsFree(A1));
            Assert.True(IsFree(A2));
        });
    }
}

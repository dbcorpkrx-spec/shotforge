using ShotForge.Core.Settings;

namespace ShotForge.Core.Hotkeys;

public enum HotkeyRowState
{
    /// <summary>Registered with Windows and ready to use.</summary>
    Working,
    /// <summary>Another program (or Windows itself) already owns the combination.</summary>
    InUse,
    /// <summary>The settings text cannot be read as a key combination.</summary>
    Invalid,
    /// <summary>The action has no hotkey on purpose.</summary>
    Disabled,
}

public sealed record HotkeyStatusRow(string Action, string Label, string Hotkey, HotkeyRowState State)
{
    public bool IsProblem => State is HotkeyRowState.InUse or HotkeyRowState.Invalid;

    /// <summary>True when the problem involves Print Screen, which Windows 11 can claim for its own snipping tool.</summary>
    /// <summary>True for Print Screen on its own, with no modifier key.</summary>
    public bool IsBarePrintScreen =>
        HotkeyGesture.TryParse(Hotkey, out HotkeyGesture g) && g.Modifiers == 0 && g.Key == System.Windows.Input.Key.PrintScreen;

    public bool InvolvesPrintScreen =>
        IsProblem && HotkeyGesture.TryParse(Hotkey, out HotkeyGesture g) && g.Key == System.Windows.Input.Key.PrintScreen;
}

/// <summary>Turns "what the settings say" plus "what Windows accepted" into rows a window can show.</summary>
public static class HotkeyStatus
{
    public static IReadOnlyList<HotkeyStatusRow> Build(
        IReadOnlyDictionary<string, string> hotkeys, IReadOnlyList<HotkeyBindingFailure> failures)
    {
        var rows = new List<HotkeyStatusRow>();
        foreach (string action in HotkeyActions.All)
        {
            string text = hotkeys.TryGetValue(action, out string? t) ? t : "";
            HotkeyBindingFailure? failure = failures.FirstOrDefault(f => f.Action == action);

            HotkeyRowState state =
                failure is not null ? (failure.Reason == HotkeyFailure.Invalid ? HotkeyRowState.Invalid : HotkeyRowState.InUse)
                : string.IsNullOrWhiteSpace(text) ? HotkeyRowState.Disabled
                : HotkeyRowState.Working;

            rows.Add(new HotkeyStatusRow(action, HotkeyActions.Label(action), text, state));
        }
        return rows;
    }
}

/// <summary>Decides when the start-up status window is worth showing.</summary>
public static class StartupNotice
{
    /// <summary>Stable text describing a set of failures, used to tell "same problem as last time" from "a new problem".</summary>
    public static string Signature(IEnumerable<HotkeyBindingFailure> failures) =>
        string.Join(';', failures.OrderBy(f => f.Action, StringComparer.Ordinal).Select(f => $"{f.Action}={f.Text}:{f.Reason}"));

    /// <summary>
    /// Show on the very first run (so the user learns the program lives in the tray and what its hotkeys are), and again
    /// whenever hotkeys fail in a way the user has not been told about yet. A permanent conflict is reported once, not at every login.
    /// </summary>
    public static bool ShouldShow(AppSettings settings, IReadOnlyList<HotkeyBindingFailure> failures, bool printScreenAdvice = false) =>
        !settings.WelcomeShown
        || (failures.Count > 0 && Signature(failures) != settings.AcknowledgedHotkeyProblems)
        || (printScreenAdvice && !settings.PrintScreenAdviceShown);

    public static void Acknowledge(AppSettings settings, IReadOnlyList<HotkeyBindingFailure> failures, bool printScreenAdvice = false)
    {
        settings.WelcomeShown = true;
        settings.AcknowledgedHotkeyProblems = Signature(failures);
        if (printScreenAdvice) settings.PrintScreenAdviceShown = true;
    }
}

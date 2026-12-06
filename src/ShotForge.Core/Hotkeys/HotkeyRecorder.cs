using System.Windows.Input;

namespace ShotForge.Core.Hotkeys;

public enum RecorderKind
{
    /// <summary>Not a recording key: let the control handle it (plain Tab keeps keyboard navigation working).</summary>
    PassThrough,
    /// <summary>Stop recording and keep the current hotkey.</summary>
    Cancel,
    /// <summary>Remove the hotkey from this action.</summary>
    Clear,
    /// <summary>A complete combination was pressed.</summary>
    Record,
    /// <summary>Only modifiers are down so far; show them as a preview.</summary>
    ModifiersOnly,
}

public readonly record struct RecorderResult(RecorderKind Kind, HotkeyGesture Gesture = default, string Preview = "");

/// <summary>Decides what a key press means while the user is recording a hotkey. Pure logic, so it is testable without a keyboard.</summary>
public static class HotkeyRecorder
{
    public static RecorderResult Interpret(ModifierKeys modifiers, Key key)
    {
        if (modifiers == ModifierKeys.None)
        {
            if (key == Key.Tab) return new RecorderResult(RecorderKind.PassThrough);
            if (key == Key.Escape) return new RecorderResult(RecorderKind.Cancel);
            if (key is Key.Back or Key.Delete) return new RecorderResult(RecorderKind.Clear);
        }

        if (HotkeyGesture.TryFromKeyEvent(modifiers, key, out HotkeyGesture gesture))
            return new RecorderResult(RecorderKind.Record, gesture);

        return new RecorderResult(RecorderKind.ModifiersOnly, Preview: HotkeyGesture.FormatModifiers(modifiers));
    }
}

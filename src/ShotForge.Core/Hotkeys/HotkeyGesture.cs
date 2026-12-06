using System.Windows.Input;
using static ShotForge.Core.Capture.NativeMethods;

namespace ShotForge.Core.Hotkeys;

/// <summary>A key combination such as <c>Ctrl+Shift+1</c>. Parsed from and formatted to the text stored in the settings file.</summary>
public readonly record struct HotkeyGesture(uint Modifiers, uint VirtualKey)
{
    // Several WPF Key values share one number (Key.Snapshot == Key.PrintScreen); pick the name people expect to read.
    private static readonly Dictionary<Key, string> PreferredNames = new()
    {
        [Key.PrintScreen] = "PrintScreen",
        [Key.Next] = "PageDown",
        [Key.Prior] = "PageUp",
        [Key.Return] = "Enter",
        [Key.Capital] = "CapsLock",
    };

    public bool HasModifier(uint modifier) => (Modifiers & modifier) != 0;

    /// <summary>True for combinations that include Ctrl, Alt or Win (Shift alone still types capital letters).</summary>
    public bool HasCommandModifier => (Modifiers & (MOD_CONTROL | MOD_ALT | MOD_WIN)) != 0;

    public Key Key => KeyInterop.KeyFromVirtualKey((int)VirtualKey);

    /// <summary>Function keys, Print Screen, Pause and Scroll Lock are safe to bind without a modifier; any other key would break typing.</summary>
    public bool IsStandaloneKey =>
        Key is (>= Key.F1 and <= Key.F24) or Key.PrintScreen or Key.Pause or Key.Scroll;

    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        uint modifiers = 0;
        Key? key = null;

        foreach (string raw in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl" or "control": modifiers |= MOD_CONTROL; break;
                case "alt": modifiers |= MOD_ALT; break;
                case "shift": modifiers |= MOD_SHIFT; break;
                case "win" or "windows": modifiers |= MOD_WIN; break;
                default:
                    if (key is not null) return false; // two non-modifier keys
                    // "1" means the digit key; Key.D1 is its enum name.
                    string name = raw.Length == 1 && char.IsDigit(raw[0]) ? "D" + raw : raw;
                    if (!Enum.TryParse(name, ignoreCase: true, out Key parsed) || parsed == Key.None) return false;
                    key = parsed;
                    break;
            }
        }

        if (key is null) return false;
        int vk = KeyInterop.VirtualKeyFromKey(key.Value);
        if (vk == 0) return false;

        gesture = new HotkeyGesture(modifiers, (uint)vk);
        return true;
    }

    /// <summary>Builds a gesture from what WPF reports for a key press. Returns false for a bare modifier key.</summary>
    public static bool TryFromKeyEvent(ModifierKeys modifiers, Key key, out HotkeyGesture gesture)
    {
        gesture = default;
        if (key is Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System or Key.ImeProcessed or Key.DeadCharProcessed)
            return false;

        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0) return false;

        uint mods = 0;
        if (modifiers.HasFlag(ModifierKeys.Control)) mods |= MOD_CONTROL;
        if (modifiers.HasFlag(ModifierKeys.Alt)) mods |= MOD_ALT;
        if (modifiers.HasFlag(ModifierKeys.Shift)) mods |= MOD_SHIFT;
        if (modifiers.HasFlag(ModifierKeys.Windows)) mods |= MOD_WIN;

        gesture = new HotkeyGesture(mods, (uint)vk);
        return true;
    }

    /// <summary>Text for a modifier-only state while the user is still holding keys, e.g. "Ctrl+Shift+".</summary>
    public static string FormatModifiers(ModifierKeys modifiers)
    {
        var parts = new List<string>(4);
        if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        return parts.Count == 0 ? "" : string.Join('+', parts) + "+";
    }

    /// <summary>Canonical text, in a fixed modifier order, that <see cref="TryParse"/> reads back to the same gesture.</summary>
    public override string ToString()
    {
        var parts = new List<string>(5);
        if (HasModifier(MOD_CONTROL)) parts.Add("Ctrl");
        if (HasModifier(MOD_ALT)) parts.Add("Alt");
        if (HasModifier(MOD_SHIFT)) parts.Add("Shift");
        if (HasModifier(MOD_WIN)) parts.Add("Win");

        Key key = Key;
        if (PreferredNames.TryGetValue(key, out string? preferred)) parts.Add(preferred);
        else if (key is >= Key.D0 and <= Key.D9) parts.Add(((int)key - (int)Key.D0).ToString());
        else parts.Add(key.ToString());

        return string.Join('+', parts);
    }
}

namespace ShotForge.Core.Hotkeys;

/// <summary>Windows setting "Use the Print screen button to open screen capture" (HKCU\Control Panel\Keyboard).</summary>
public enum PrintScreenSetting
{
    /// <summary>Explicitly off: Windows leaves Print Screen to applications.</summary>
    Off,
    /// <summary>Explicitly on: Windows opens its own snipping tool on Print Screen.</summary>
    On,
    /// <summary>No value stored. On recent Windows 11 builds the feature may then be active by default.</summary>
    Unset,
    /// <summary>The value could not be read or has an unexpected type.</summary>
    Unknown,
}

/// <summary>
/// Decides whether to warn that Windows might take the Print Screen key. Registering a hotkey can succeed and Windows can still
/// act on the key itself, so "the hotkey is registered" does not prove the key reaches the program.
/// </summary>
public static class PrintScreenAdvisor
{
    public static PrintScreenSetting FromRegistryValue(object? value) => value switch
    {
        null => PrintScreenSetting.Unset,
        int v => v == 0 ? PrintScreenSetting.Off : PrintScreenSetting.On,
        _ => PrintScreenSetting.Unknown,
    };

    /// <summary>
    /// True when a bare Print Screen (no Ctrl/Alt/Shift/Win) is bound to an action and the Windows setting is not known to be off.
    /// Only the bare key is considered: the Windows feature is attached to Print Screen on its own.
    /// </summary>
    public static bool MayBeIntercepted(PrintScreenSetting setting, IEnumerable<HotkeyStatusRow> rows) =>
        setting != PrintScreenSetting.Off && rows.Any(r => r.IsBarePrintScreen && r.State != HotkeyRowState.Disabled);

    public static string Describe(PrintScreenSetting setting) => setting switch
    {
        PrintScreenSetting.Off => "desligada",
        PrintScreenSetting.On => "LIGADA (o Windows pode tratar o Print Screen sozinho)",
        PrintScreenSetting.Unset => "não definida (em versões recentes do Windows 11 pode estar ligada)",
        _ => "não foi possível ler",
    };
}

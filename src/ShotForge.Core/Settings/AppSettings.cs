using System.IO;
using System.Text.Json;

namespace ShotForge.Core.Settings;

/// <summary>User settings stored as JSON in %APPDATA%\ShotForge\settings.json. Edit the file and restart to change hotkeys.</summary>
public sealed class AppSettings
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static string DefaultPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ShotForge", "settings.json");

    public string LibraryFolder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "ShotForge");

    /// <summary>
    /// Hotkey text per action. Region/scrolling/OCR sit on Print Screen with different modifiers; Windows can claim a
    /// bare Print Screen for its own snipping tool (Settings > Accessibility > Keyboard > "Use the Print screen button
    /// to open screen capture"), in which case ShotForge reports it as in use and the user picks another combination.
    /// </summary>
    public Dictionary<string, string> Hotkeys { get; set; } = new()
    {
        [HotkeyActions.Region] = "PrintScreen",
        [HotkeyActions.Fullscreen] = "Ctrl+Shift+2",
        [HotkeyActions.Window] = "Ctrl+Shift+3",
        [HotkeyActions.Scrolling] = "Ctrl+Alt+PrintScreen",
        [HotkeyActions.GrabText] = "Ctrl+PrintScreen",
    };

    /// <summary>False until the first-run window has been shown once.</summary>
    public bool WelcomeShown { get; set; }

    /// <summary>
    /// The hotkey problems the user has already been told about (see <see cref="Hotkeys.StartupNotice"/>), so a hotkey
    /// that stays taken by another program is explained once instead of at every Windows login.
    /// </summary>
    public string AcknowledgedHotkeyProblems { get; set; } = "";

    /// <summary>True once the "Windows may take the Print Screen key" advice has been shown, so it appears once, not every start.</summary>
    public bool PrintScreenAdviceShown { get; set; }

    public bool OpenEditorAfterCapture { get; set; } = true;
    public bool UseQuickOverlay { get; set; } = true;
    public bool CopyToClipboardAfterCapture { get; set; }

    /// <summary>BCP-47 tag such as "pt-BR" or "en-US". Empty uses the Windows profile languages.</summary>
    public string OcrLanguage { get; set; } = "";

    public string DefaultColor { get; set; } = "#FFE53935";
    public double DefaultStrokeWidth { get; set; } = 4;

    public static AppSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        if (!File.Exists(path)) return new AppSettings();

        try
        {
            AppSettings loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options) ?? new AppSettings();

            // Fill any action the file does not mention, so a settings file from an older version keeps working.
            foreach (var (action, gesture) in new AppSettings().Hotkeys)
                loaded.Hotkeys.TryAdd(action, gesture);
            return loaded;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"O arquivo de configuração {path} está inválido: {ex.Message}", ex);
        }
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Options));
    }
}

public static class HotkeyActions
{
    public const string Region = "Region";
    public const string Fullscreen = "Fullscreen";
    public const string Window = "Window";
    public const string Scrolling = "Scrolling";
    public const string GrabText = "GrabText";

    /// <summary>Every action that can have a hotkey, in the order the settings window lists them.</summary>
    public static IReadOnlyList<string> All { get; } = new[] { Region, Fullscreen, Window, Scrolling, GrabText };

    public static string Label(string action) => action switch
    {
        Region => "Capturar região",
        Fullscreen => "Capturar tela cheia",
        Window => "Capturar janela",
        Scrolling => "Captura com rolagem",
        GrabText => "Copiar texto da tela (OCR)",
        _ => action,
    };
}

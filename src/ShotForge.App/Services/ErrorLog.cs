using System.IO;

namespace ShotForge.App.Services;

/// <summary>Appends unexpected errors to %APPDATA%\ShotForge\error.log so a failure in a background hotkey is not silent.</summary>
internal static class ErrorLog
{
    public static string Path { get; } =
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ShotForge", "error.log");

    public static void Write(Exception exception, string context) =>
        Append($"{context}{Environment.NewLine}{exception}");

    /// <summary>A line of context that is not an exception, e.g. which hotkeys could not be registered at start-up.</summary>
    public static void Info(string message) => Append(message);

    private static void Append(string body)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.AppendAllText(Path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {body}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (IOException) { /* nothing sensible to do if the log itself cannot be written */ }
        catch (UnauthorizedAccessException) { }
    }
}

using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using ShotForge.Core.Capture;
using ShotForge.Core.Geometry;
using ShotForge.Core.Hotkeys;
using ShotForge.Core.Imaging;
using ShotForge.Core.Ocr;
using ShotForge.Core.Settings;

namespace ShotForge.App.Services;

public sealed record LibraryCheck(string Path, bool Exists, bool Writable, int FileCount, string? Error);

public sealed record CaptureCheck(bool Succeeded, string Detail);

/// <summary>
/// A plain-text description of this computer and this installation, for when something does not work and the person
/// who sees it is not the person who can debug it: they copy the report from the tray menu and send it.
/// </summary>
internal static class DiagnosticsReport
{
    public static string Collect(AppSettings settings, IReadOnlyList<HotkeyStatusRow> hotkeys)
    {
        return Build(
            version: AppVersion(),
            osDescription: $"{RuntimeInformation.OSDescription} (build {Environment.OSVersion.Version.Build}), {RuntimeInformation.OSArchitecture}",
            runtime: $"{RuntimeInformation.FrameworkDescription}, processo {RuntimeInformation.ProcessArchitecture}",
            displays: DescribeDisplays(),
            library: CheckLibrary(settings.LibraryFolder),
            settingsPath: AppSettings.DefaultPath,
            settingsExist: File.Exists(AppSettings.DefaultPath),
            hotkeys: hotkeys,
            printScreenSetting: PrintScreenAdvisor.Describe(PrintScreenSettingReader.Read()),
            capture: CheckCapture(),
            clipboard: DescribeClipboard(),
            ocrLanguages: ReadOcrLanguages(),
            ocrConfigured: settings.OcrLanguage,
            errorLogTail: TailOfErrorLog(40));
    }

    /// <summary>Formats already-gathered facts. Pure, so the layout is covered by tests without touching the machine.</summary>
    public static string Build(
        string version, string osDescription, string runtime, string displays,
        LibraryCheck library, string settingsPath, bool settingsExist,
        IReadOnlyList<HotkeyStatusRow> hotkeys, string printScreenSetting,
        CaptureCheck capture, string clipboard, string ocrLanguages, string ocrConfigured, string errorLogTail)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"ShotForge {version} — relatório de diagnóstico ({DateTime.Now:yyyy-MM-dd HH:mm:ss})");
        sb.AppendLine();

        sb.AppendLine("== Sistema ==");
        sb.AppendLine($"Windows: {osDescription}");
        sb.AppendLine($"Runtime: {runtime}");
        sb.AppendLine($"Telas: {displays}");
        sb.AppendLine();

        sb.AppendLine("== Atalhos ==");
        foreach (HotkeyStatusRow row in hotkeys)
        {
            string state = row.State switch
            {
                HotkeyRowState.Working => "FUNCIONANDO",
                HotkeyRowState.InUse => "EM USO POR OUTRO PROGRAMA",
                HotkeyRowState.Invalid => "INVÁLIDO",
                _ => "sem atalho",
            };
            sb.AppendLine($"{row.Label,-30} {(row.Hotkey.Length == 0 ? "—" : row.Hotkey),-24} {state}");
        }
        sb.AppendLine($"Opção do Windows \"Usar o botão Print Screen para abrir a captura de tela\": {printScreenSetting}");
        sb.AppendLine();

        sb.AppendLine("== Capturas ==");
        sb.AppendLine($"Pasta: {library.Path}");
        sb.AppendLine($"  existe: {YesNo(library.Exists)}   gravável: {YesNo(library.Writable)}   arquivos: {library.FileCount}");
        if (library.Error is not null) sb.AppendLine($"  ERRO: {library.Error}");
        sb.AppendLine($"Teste de captura da tela: {(capture.Succeeded ? "OK" : "FALHOU")} — {capture.Detail}");
        sb.AppendLine();

        sb.AppendLine("== Área de transferência ==");
        sb.AppendLine(clipboard);
        sb.AppendLine();

        sb.AppendLine("== OCR ==");
        sb.AppendLine($"Idiomas instalados no Windows: {ocrLanguages}");
        sb.AppendLine($"Idioma configurado: {(string.IsNullOrWhiteSpace(ocrConfigured) ? "(do perfil do Windows)" : ocrConfigured)}");
        sb.AppendLine();

        sb.AppendLine("== Configuração ==");
        sb.AppendLine($"{settingsPath}  (existe: {YesNo(settingsExist)})");
        sb.AppendLine();

        sb.AppendLine("== Últimas linhas do error.log ==");
        sb.AppendLine(string.IsNullOrWhiteSpace(errorLogTail) ? "(vazio — nenhum erro registrado)" : errorLogTail.TrimEnd());
        return sb.ToString();
    }

    /// <summary>
    /// Checks that the capture folder exists and that a file can really be written there, by writing and deleting one.
    /// A folder that exists but is read-only (or redirected to an offline drive) is exactly the kind of fault
    /// that makes "no capture is ever saved".
    /// </summary>
    public static LibraryCheck CheckLibrary(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
            return new LibraryCheck(folder ?? "", false, false, 0, "o caminho da pasta está vazio");

        try
        {
            bool existed = Directory.Exists(folder);
            Directory.CreateDirectory(folder);

            string probe = Path.Combine(folder, $".write-test-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probe, "x");
            File.Delete(probe);

            int count = Directory.EnumerateFiles(folder).Count(f =>
                f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".shotx", StringComparison.OrdinalIgnoreCase));
            return new LibraryCheck(folder, existed, true, count, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new LibraryCheck(folder, Directory.Exists(folder), false, 0, ex.Message);
        }
    }

    private static CaptureCheck CheckCapture()
    {
        try
        {
            var timer = Stopwatch.StartNew();
            RectI screen = ScreenCapturer.MonitorFromCursor();
            PixelBuffer sample = ScreenCapturer.Capture(screen.X, screen.Y, Math.Min(200, screen.Width), Math.Min(200, screen.Height));
            timer.Stop();

            // A capture that "succeeds" but returns pure black means the graphics stack refused to hand over pixels
            // (some remote-desktop and virtual-GPU setups do this).
            bool allBlack = true;
            for (int i = 0; i < sample.Data.Length && allBlack; i += 4)
                if (sample.Data[i] != 0 || sample.Data[i + 1] != 0 || sample.Data[i + 2] != 0) allBlack = false;

            return allBlack
                ? new CaptureCheck(false, $"a imagem veio totalmente preta ({sample.Width}x{sample.Height}); o Windows pode estar bloqueando a captura nesta sessão")
                : new CaptureCheck(true, $"{sample.Width}x{sample.Height} px capturados em {timer.ElapsedMilliseconds} ms");
        }
        catch (Exception ex)
        {
            return new CaptureCheck(false, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private static string DescribeDisplays()
    {
        try
        {
            RectI virtualScreen = ScreenCapturer.VirtualScreen;
            RectI primary = ScreenCapturer.MonitorFromCursor();
            uint dpi = GetDpiForSystem();
            return $"área virtual {virtualScreen.Width}x{virtualScreen.Height} (origem {virtualScreen.X},{virtualScreen.Y}); " +
                   $"monitor atual {primary.Width}x{primary.Height}; escala do sistema {dpi * 100 / 96}%";
        }
        catch (Exception ex)
        {
            return $"não foi possível ler ({ex.Message})";
        }
    }

    /// <summary>Whether the clipboard can be opened right now and which clipboard managers are running (names only).</summary>
    private static string DescribeClipboard()
    {
        ClipboardProbe probe = ClipboardHelper.Probe();
        string state = probe.Free
            ? "livre agora"
            : $"OCUPADA agora{(probe.Holder is null ? "" : $" pelo programa “{probe.Holder}”")}";

        string[] managers;
        Process[] processes = Process.GetProcesses();
        try
        {
            managers = processes
                .Select(p => p.ProcessName)
                .Where(n => System.Text.RegularExpressions.Regex.IsMatch(n, "clip|ditto|clibor|clipx|rdpclip", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n).ToArray();
        }
        finally
        {
            foreach (Process p in processes) p.Dispose();
        }

        return $"Estado: {state}\nGerenciadores de área de transferência em execução: {(managers.Length == 0 ? "nenhum detectado" : string.Join(", ", managers))}\n" +
               "(Esses programas abrem a área de transferência a cada cópia e podem atrapalhar copiar texto.)";
    }

    private static string ReadOcrLanguages()
    {
        try
        {
            IReadOnlyList<string> languages = OcrService.InstalledLanguages;
            return languages.Count == 0 ? "NENHUM (o OCR não vai funcionar)" : string.Join(", ", languages);
        }
        catch (Exception ex)
        {
            return $"não foi possível ler ({ex.GetType().Name})";
        }
    }

    private static string TailOfErrorLog(int lines)
    {
        try
        {
            return File.Exists(ErrorLog.Path)
                ? string.Join(Environment.NewLine, File.ReadLines(ErrorLog.Path).TakeLast(lines))
                : "";
        }
        catch (IOException) { return ""; }
    }

    private static string AppVersion() =>
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "?";

    private static string YesNo(bool value) => value ? "sim" : "NÃO";

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();
}

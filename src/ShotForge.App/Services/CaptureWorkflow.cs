using System.IO;
using System.Windows;
using ShotForge.App.Capture;
using ShotForge.App.Editor;
using ShotForge.Core.Capture;
using ShotForge.Core.Documents;
using ShotForge.Core.Geometry;
using ShotForge.Core.Hotkeys;
using ShotForge.Core.Imaging;
using ShotForge.Core.Ocr;
using ShotForge.Core.Settings;

namespace ShotForge.App.Services;

/// <summary>
/// The capture modes end to end: pick an area, grab pixels, save to the library, open the editor.
/// Everything here runs on the UI thread except the scroll loop and OCR, which are awaited.
/// </summary>
internal sealed class CaptureWorkflow
{
    private const uint VkEscape = 0x1B;

    private readonly AppSettings _settings;
    private readonly LibraryStore _library;
    private readonly HotkeyManager _hotkeys;
    private readonly Action<string, string, bool> _notify;
    private bool _busy;

    public CaptureWorkflow(AppSettings settings, LibraryStore library, HotkeyManager hotkeys, Action<string, string, bool> notify)
    {
        _settings = settings;
        _library = library;
        _hotkeys = hotkeys;
        _notify = notify;
    }

    // ------------------------------------------------------------------ region / window / fullscreen

    public void CaptureRegion(bool windowOnly)
    {
        if (!TryBegin()) return;
        try
        {
            RectI screen = ScreenCapturer.VirtualScreen;
            PixelBuffer frozen = ScreenCapturer.Capture(screen);
            if (RegionSelectorWindow.Pick(frozen, screen, windowOnly) is not { } area) return;

            Deliver(frozen.Crop(area.X - screen.X, area.Y - screen.Y, area.Width, area.Height));
        }
        catch (Exception ex) { Fail(ex, "Captura de região"); }
        finally { _busy = false; }
    }

    public void CaptureFullscreen()
    {
        if (!TryBegin()) return;
        try
        {
            // "Full screen" means the monitor the cursor is on; the whole virtual desktop is rarely what anyone wants.
            Deliver(ScreenCapturer.Capture(ScreenCapturer.MonitorFromCursor()));
        }
        catch (Exception ex) { Fail(ex, "Captura de tela cheia"); }
        finally { _busy = false; }
    }

    // ------------------------------------------------------------------ scrolling

    public async void CaptureScrolling()
    {
        if (!TryBegin()) return;
        int? escapeHotkey = null;
        var cancel = new CancellationTokenSource();
        try
        {
            RectI screen = ScreenCapturer.VirtualScreen;
            PixelBuffer frozen = ScreenCapturer.Capture(screen);
            RectI? picked = RegionSelectorWindow.Pick(frozen, screen, windowOnly: false,
                hint: "Selecione a área que vai rolar · a rolagem é automática · Esc interrompe");
            if (picked is not { } area) return;

            if (area.Width < 40 || area.Height < 80)
            {
                _notify("Área pequena demais", "Selecione uma área de pelo menos 40 × 80 px para a captura com rolagem.", true);
                return;
            }

            // Let the overlay finish disappearing so it is not in the first frame.
            await Task.Delay(350);

            // Esc stops the capture and keeps what was captured so far. Registered only for this run.
            escapeHotkey = _hotkeys.Register(new HotkeyGesture(0, VkEscape), () => cancel.Cancel());

            int centerX = area.X + area.Width / 2, centerY = area.Y + area.Height / 2;
            ScrollResult result = await Task.Run(() => ScrollCaptureSession.Run(
                grabFrame: () => ScreenCapturer.Capture(area),
                scrollDown: notches => ScrollInput.WheelDownAt(centerX, centerY, notches),
                options: new ScrollOptions(),
                cancel: cancel.Token));

            Deliver(result.Image);

            string summary = $"{result.Frames} quadros, {result.Image.Width} × {result.Image.Height} px.";
            _notify(result.ReachedEnd ? "Captura com rolagem concluída" : "Captura com rolagem parcial",
                result.StopReason is null ? summary : $"{summary} {result.StopReason}", !result.ReachedEnd && result.StopReason?.Contains("alinhar") == true);
        }
        catch (Exception ex) { Fail(ex, "Captura com rolagem"); }
        finally
        {
            if (escapeHotkey is int id) _hotkeys.Unregister(id);
            cancel.Dispose();
            _busy = false;
        }
    }

    // ------------------------------------------------------------------ grab text

    public async void GrabText()
    {
        if (!TryBegin()) return;
        try
        {
            RectI screen = ScreenCapturer.VirtualScreen;
            PixelBuffer frozen = ScreenCapturer.Capture(screen);
            if (RegionSelectorWindow.Pick(frozen, screen, windowOnly: false,
                    hint: "Selecione o texto a copiar · Esc cancela") is not { } area) return;

            PixelBuffer image = frozen.Crop(area.X - screen.X, area.Y - screen.Y, area.Width, area.Height);
            string? language = string.IsNullOrWhiteSpace(_settings.OcrLanguage) ? null : _settings.OcrLanguage;
            OcrResult result = await OcrService.RecognizeAsync(image, language);

            if (result.Text.Length == 0)
            {
                _notify("Copiar texto", "Nenhum texto encontrado na área selecionada.", false);
                return;
            }

            if (!ClipboardHelper.TrySetText(result.Text))
            {
                // The text took real work to produce; never throw it away because the clipboard was busy. Show it so the
                // user can copy it by hand, and say who is holding the clipboard.
                ErrorLog.Info($"Copiar texto: {ClipboardHelper.LastFailure}");
                var window = new TextResultWindow(result, ClipboardHelper.LastFailure);
                window.Show();
                window.Topmost = true;
                window.Topmost = false;
                window.Activate();
                return;
            }

            string preview = result.Text.Replace("\r", "").Replace('\n', ' ');
            if (preview.Length > 90) preview = preview[..90] + "…";
            _notify($"Texto copiado ({result.Text.Length} caracteres)", preview, false);
        }
        catch (InvalidOperationException ex) { _notify("Copiar texto (OCR)", ex.Message, true); }
        catch (Exception ex) { Fail(ex, "Copiar texto (OCR)"); }
        finally { _busy = false; }
    }

    // ------------------------------------------------------------------ opening / delivering

    /// <summary>Opens a library file (.png or .shotx) in the editor.</summary>
    public void OpenFile(string path)
    {
        try
        {
            EditorDocument document = path.EndsWith(EditorDocument.Extension, StringComparison.OrdinalIgnoreCase)
                ? EditorDocument.Load(path)
                : new EditorDocument(PixelBuffer.FromFile(path));
            ShowEditor(document, path);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException)
        {
            MessageBox.Show($"Não foi possível abrir {Path.GetFileName(path)}.\n\n{ex.Message}", "ShotForge",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Deliver(PixelBuffer image)
    {
        // Written before anything else so the capture survives even if the editor or the clipboard fails afterwards.
        string path = _library.NewCapturePath();
        File.WriteAllBytes(path, image.ToPng());

        bool copied = _settings.CopyToClipboardAfterCapture && ClipboardHelper.TrySetImage(image.ToBitmapSource());
        bool clipboardFailed = _settings.CopyToClipboardAfterCapture && !copied;
        if (clipboardFailed) ErrorLog.Info($"Copiar captura: {ClipboardHelper.LastFailure}");

        if (_settings.OpenEditorAfterCapture && _settings.UseQuickOverlay)
        {
            var overlay = new QuickOverlayWindow(
                image,
                path,
                openEditor: () => ShowEditor(new EditorDocument(image), path),
                pinImage: () => ShowPin(image, path),
                alreadyCopied: copied);
            overlay.Show();
        }
        else if (_settings.OpenEditorAfterCapture)
        {
            ShowEditor(new EditorDocument(image), path);
        }
        else if (clipboardFailed)
        {
            _notify("Captura salva (cópia falhou)", ClipboardHelper.LastFailure ?? "Não foi possível copiar para a área de transferência.", true);
        }
        else
        {
            _notify("Captura salva", Path.GetFileName(path), false);
        }
    }

    private void ShowPin(PixelBuffer image, string path)
    {
        var pin = new PinnedImageWindow(image, img => ShowEditor(new EditorDocument(img), path));
        pin.Show();
    }

    private void ShowEditor(EditorDocument document, string path)
    {
        var window = new EditorWindow(document, path, _settings);
        window.Show();
        // Windows can refuse to raise a window opened from a background hotkey; toggling Topmost reliably brings it forward.
        window.Topmost = true;
        window.Topmost = false;
        window.Activate();
    }

    // ------------------------------------------------------------------ plumbing

    private bool TryBegin()
    {
        if (_busy) return false; // a selection overlay or scroll capture is already running
        _busy = true;
        return true;
    }

    private void Fail(Exception ex, string context)
    {
        ErrorLog.Write(ex, context);
        _notify($"{context} falhou", ex.Message, true);
    }
}

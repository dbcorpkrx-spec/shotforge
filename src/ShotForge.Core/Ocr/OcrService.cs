using System.Runtime.InteropServices.WindowsRuntime;
using ShotForge.Core.Geometry;
using ShotForge.Core.Imaging;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace ShotForge.Core.Ocr;

public sealed record OcrLine(string Text, RectD Bounds);

public sealed record OcrResult(string Text, IReadOnlyList<OcrLine> Lines, string Language);

/// <summary>
/// Text recognition with the Windows 10/11 built-in engine (Windows.Media.Ocr). It runs fully offline and
/// supports every language that has its OCR capability installed (Settings > Time &amp; language > Language).
/// </summary>
public static class OcrService
{
    public static IReadOnlyList<string> InstalledLanguages =>
        OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag).ToList();

    public static async Task<OcrResult> RecognizeAsync(PixelBuffer image, string? languageTag = null)
    {
        OcrEngine? engine = string.IsNullOrWhiteSpace(languageTag)
            ? OcrEngine.TryCreateFromUserProfileLanguages()
            : OcrEngine.TryCreateFromLanguage(new Language(languageTag));

        if (engine is null)
        {
            string installed = InstalledLanguages.Count == 0 ? "nenhum" : string.Join(", ", InstalledLanguages);
            throw new InvalidOperationException(
                $"O Windows não tem um pacote de OCR para o idioma solicitado ({languageTag ?? "idiomas do perfil"}). " +
                $"Idiomas de OCR instalados: {installed}. Instale em Configurações > Hora e idioma > Idioma e região.");
        }

        uint limit = OcrEngine.MaxImageDimension;
        if (image.Width > limit || image.Height > limit)
            throw new InvalidOperationException(
                $"A imagem ({image.Width}x{image.Height}) excede o limite do OCR do Windows ({limit} px por lado). Selecione uma área menor.");

        using SoftwareBitmap bitmap = SoftwareBitmap.CreateCopyFromBuffer(
            image.Data.AsBuffer(), BitmapPixelFormat.Bgra8, image.Width, image.Height, BitmapAlphaMode.Ignore);

        Windows.Media.Ocr.OcrResult recognized = await engine.RecognizeAsync(bitmap);

        var lines = new List<OcrLine>();
        foreach (Windows.Media.Ocr.OcrLine line in recognized.Lines)
        {
            if (line.Words.Count == 0) continue;
            double left = line.Words.Min(w => w.BoundingRect.Left);
            double top = line.Words.Min(w => w.BoundingRect.Top);
            double right = line.Words.Max(w => w.BoundingRect.Right);
            double bottom = line.Words.Max(w => w.BoundingRect.Bottom);
            lines.Add(new OcrLine(line.Text, new RectD(left, top, right - left, bottom - top)));
        }

        string text = string.Join(Environment.NewLine, lines.Select(l => l.Text));
        return new OcrResult(text, lines, engine.RecognizerLanguage.LanguageTag);
    }
}

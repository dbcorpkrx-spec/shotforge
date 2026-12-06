using System.Windows;
using ShotForge.App.Services;
using ShotForge.Core.Ocr;

namespace ShotForge.App.Editor;

public partial class TextResultWindow : Window
{
    /// <param name="clipboardNote">Set when the automatic copy failed: shown so the user knows the text is here, not lost.</param>
    public TextResultWindow(OcrResult result, string? clipboardNote = null)
    {
        InitializeComponent();
        WindowBackdrop.Apply(this);
        ResultBox.Text = result.Text;
        InfoText.Text = result.Lines.Count == 0
            ? "Nenhum texto encontrado"
            : $"{result.Lines.Count} linha(s) · idioma {result.Language}";
        if (clipboardNote is not null)
        {
            NoteText.Text = clipboardNote + " O texto reconhecido está aqui: use “Copiar tudo” para tentar de novo.";
            NoteText.Visibility = Visibility.Visible;
        }
        Loaded += (_, _) => { ResultBox.Focus(); ResultBox.SelectAll(); };
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        string text = string.IsNullOrEmpty(ResultBox.SelectedText) ? ResultBox.Text : ResultBox.SelectedText;
        if (!ClipboardHelper.TrySetText(text))
            MessageBox.Show(this, ClipboardHelper.LastFailure ?? "A área de transferência está ocupada por outro programa. Tente novamente.",
                "ShotForge", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}

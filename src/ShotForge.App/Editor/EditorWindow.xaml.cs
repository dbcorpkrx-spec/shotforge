using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using ShotForge.App.Rendering;
using ShotForge.App.Services;
using ShotForge.Core.Documents;
using ShotForge.Core.Geometry;
using ShotForge.Core.Imaging;
using ShotForge.Core.Ocr;
using ShotForge.Core.Settings;

namespace ShotForge.App.Editor;

public partial class EditorWindow : Window
{
    private static readonly string[] Palette =
    {
        "#FFE53935", "#FFFB8C00", "#FFFDD835", "#FF43A047", "#FF1E88E5", "#FF8E24AA", "#FF111111", "#FFFFFFFF",
    };

    private readonly AppSettings _settings;
    private readonly Dictionary<EditorTool, string> _toolColors = new();
    private string _sourcePath;
    private bool _suppress;
    private bool _dirty;
    private double _zoom = 1;
    private PointD _lastPointer;

    private TextBox? _textBox;
    private TextAnnotation? _editingText;
    private string _editingOriginal = "";

    public EditorWindow(EditorDocument document, string sourcePath, AppSettings settings)
    {
        InitializeComponent();
        _sourcePath = sourcePath;
        _settings = settings;

        foreach (EditorTool tool in Enum.GetValues<EditorTool>())
            _toolColors[tool] = settings.DefaultColor;
        _toolColors[EditorTool.Highlight] = "#FFFDD835";

        Surface.CurrentStroke = settings.DefaultStrokeWidth;
        StrokeSlider.Value = settings.DefaultStrokeWidth;
        StrokeLabel.Text = settings.DefaultStrokeWidth.ToString("0");

        BuildSwatches();
        foreach (RadioButton radio in ToolPanel.Children.OfType<RadioButton>())
            radio.Checked += OnToolChecked;

        Surface.DocumentChanged += OnDocumentChanged;
        Surface.SelectionChanged += OnSelectionChanged;
        Surface.TextEditRequested += BeginTextEdit;
        Surface.PointerMoved += p => { _lastPointer = p; UpdateStatus(); };

        Surface.SetDocument(document);
        _dirty = false;
        ApplyTool(EditorTool.Arrow);
        UpdateChrome();

        Loaded += (_, _) => { FitToWindow(); Surface.Focus(); };
    }

    // ------------------------------------------------------------------ tools & style

    private void BuildSwatches()
    {
        foreach (string hex in Palette)
        {
            Color color = AnnotationRenderer.ColorOf(hex);
            var swatch = new Button
            {
                Width = 20, Height = 20, Margin = new Thickness(2, 0, 2, 0), Cursor = Cursors.Hand,
                Background = new SolidColorBrush(color),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x5F, 0x63, 0x6B)),
                BorderThickness = new Thickness(1),
                Tag = hex,
                ToolTip = hex[3..],
                Template = SwatchTemplate(),
            };
            swatch.Click += (_, _) => OnColorPicked(hex);
            Swatches.Children.Add(swatch);
        }
    }

    private static ControlTemplate SwatchTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        return new ControlTemplate(typeof(Button)) { VisualTree = border };
    }

    private void OnToolChecked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string name } && Enum.TryParse(name, out EditorTool tool))
            ApplyTool(tool);
    }

    private void ApplyTool(EditorTool tool)
    {
        if (Surface.Tool == EditorTool.Crop && tool != EditorTool.Crop) Surface.CancelCrop();
        EndTextEdit(commit: true);

        Surface.Tool = tool;
        Surface.CurrentColor = _toolColors[tool];
        Surface.Cursor = tool == EditorTool.Select ? Cursors.Arrow : Cursors.Cross;
        Surface.InvalidateVisual();
        MarkCurrentSwatch();
    }

    private void SelectToolFromKeyboard(EditorTool tool)
    {
        foreach (RadioButton radio in ToolPanel.Children.OfType<RadioButton>())
            if ((string?)radio.Tag == tool.ToString()) { radio.IsChecked = true; return; }
    }

    private void OnColorPicked(string hex)
    {
        _toolColors[Surface.Tool] = hex;
        Surface.CurrentColor = hex;
        Surface.ApplyStyleToSelected(hex, null);
        MarkCurrentSwatch();
        Surface.Focus();
    }

    private void MarkCurrentSwatch()
    {
        foreach (Button swatch in Swatches.Children.OfType<Button>())
        {
            bool current = (string?)swatch.Tag == Surface.CurrentColor;
            swatch.BorderBrush = current ? (Brush)FindResource("Accent") : new SolidColorBrush(Color.FromRgb(0x5F, 0x63, 0x6B));
            swatch.BorderThickness = new Thickness(current ? 2.5 : 1);
        }
    }

    private void OnStrokeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        // The slider raises this while XAML is still building, before the surface and label exist.
        if (_suppress || Surface is null || StrokeLabel is null) return;
        StrokeLabel.Text = e.NewValue.ToString("0");
        Surface.CurrentStroke = e.NewValue;
        Surface.ApplyStyleToSelected(null, e.NewValue, commit: false);
    }

    private void OnStrokeReleased(object sender, MouseButtonEventArgs e)
    {
        if (Surface.Selected is not null) Surface.Commit();
    }

    // ------------------------------------------------------------------ document events

    private void OnDocumentChanged()
    {
        _dirty = true;
        UpdateChrome();
    }

    private void OnSelectionChanged()
    {
        if (Surface.Selected is { } selected)
        {
            _suppress = true;
            StrokeSlider.Value = Math.Clamp(selected.StrokeWidth, StrokeSlider.Minimum, StrokeSlider.Maximum);
            StrokeLabel.Text = StrokeSlider.Value.ToString("0");
            _suppress = false;
        }
        UpdateChrome();
    }

    private void UpdateChrome()
    {
        UndoButton.IsEnabled = Surface.CanUndo;
        RedoButton.IsEnabled = Surface.CanRedo;
        DeleteButton.IsEnabled = Surface.Selected is not null;
        Title = $"ShotForge — {Path.GetFileName(_sourcePath)}{(_dirty ? " •" : "")}";
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        PixelBuffer image = Surface.Document.Base;
        string crop = Surface.PendingCrop is { } c ? $"   ·   recorte {c.Width:0}×{c.Height:0} (Enter aplica)" : "";
        StatusText.Text = $"{image.Width} × {image.Height} px   ·   zoom {_zoom:P0}   ·   {_lastPointer.X:0}, {_lastPointer.Y:0}{crop}";
    }

    private void SetStatus(string message) => StatusText.Text = message;

    // ------------------------------------------------------------------ zoom

    private void SetZoom(double zoom)
    {
        _zoom = Math.Clamp(zoom, 0.05, 8);
        ZoomTransform.ScaleX = ZoomTransform.ScaleY = _zoom;
        Surface.Zoom = _zoom;
        // Downscaling needs smoothing; magnifying should show crisp pixels so the user can place marks precisely.
        RenderOptions.SetBitmapScalingMode(Surface, _zoom < 1 ? BitmapScalingMode.HighQuality : BitmapScalingMode.NearestNeighbor);
        Surface.InvalidateVisual();
        UpdateStatus();
    }

    private void FitToWindow()
    {
        if (Scroller.ActualWidth < 50 || Scroller.ActualHeight < 50) return;
        PixelBuffer image = Surface.Document.Base;
        double fit = Math.Min((Scroller.ActualWidth - 48) / image.Width, (Scroller.ActualHeight - 48) / image.Height);
        SetZoom(Math.Min(1, fit));
    }

    private void OnZoomIn(object sender, RoutedEventArgs e) => SetZoom(_zoom * 1.25);
    private void OnZoomOut(object sender, RoutedEventArgs e) => SetZoom(_zoom / 1.25);
    private void OnZoomFit(object sender, RoutedEventArgs e) => FitToWindow();
    private void OnZoomActual(object sender, RoutedEventArgs e) => SetZoom(1);

    private void OnScrollerWheel(object sender, MouseWheelEventArgs e)
    {
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
        SetZoom(_zoom * (e.Delta > 0 ? 1.1 : 1 / 1.1));
        e.Handled = true;
    }

    // ------------------------------------------------------------------ keyboard

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_textBox is not null) return; // the text box owns the keyboard while editing

        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.Z when shift: Surface.Redo(); break;
                case Key.Z: Surface.Undo(); break;
                case Key.Y: Surface.Redo(); break;
                case Key.C: CopyImage(); break;
                case Key.S: Save(); break;
                case Key.E: Export(); break;
                case Key.D0 or Key.NumPad0: FitToWindow(); break;
                case Key.D1 or Key.NumPad1: SetZoom(1); break;
                case Key.OemPlus or Key.Add: SetZoom(_zoom * 1.25); break;
                case Key.OemMinus or Key.Subtract: SetZoom(_zoom / 1.25); break;
                default: return;
            }
            e.Handled = true;
            return;
        }

        EditorTool? tool = e.Key switch
        {
            Key.V => EditorTool.Select, Key.A => EditorTool.Arrow, Key.L => EditorTool.Line,
            Key.R => EditorTool.Rectangle, Key.E => EditorTool.Ellipse, Key.P => EditorTool.Pen,
            Key.H => EditorTool.Highlight, Key.B => EditorTool.Blur, Key.T => EditorTool.Text,
            Key.S => EditorTool.Step, Key.C => EditorTool.Crop,
            _ => null,
        };
        if (tool is { } t) { SelectToolFromKeyboard(t); e.Handled = true; return; }

        switch (e.Key)
        {
            case Key.Delete or Key.Back: Surface.DeleteSelected(); e.Handled = true; break;
            case Key.Enter when Surface.PendingCrop is not null: Surface.ApplyCrop(); UpdateChrome(); e.Handled = true; break;
            case Key.Enter when Surface.Selected is TextAnnotation: Surface.BeginEditExistingText(); e.Handled = true; break;
            case Key.Escape:
                if (Surface.PendingCrop is not null) { Surface.CancelCrop(); UpdateStatus(); }
                else Surface.Select(null);
                e.Handled = true;
                break;
        }
    }

    // ------------------------------------------------------------------ in-place text editing

    private void BeginTextEdit(TextAnnotation text)
    {
        EndTextEdit(commit: true);

        _editingText = text;
        _editingOriginal = text.Text;
        Surface.EditingText = text;
        Surface.InvalidateVisual();

        var box = new TextBox
        {
            Text = text.Text,
            FontSize = text.FontSize,
            FontFamily = new FontFamily("Segoe UI"),
            FontWeight = text.Bold ? FontWeights.Bold : FontWeights.Normal,
            Foreground = new SolidColorBrush(AnnotationRenderer.ColorOf(text.Color)),
            CaretBrush = Brushes.White,
            Background = new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)),
            BorderBrush = (Brush)FindResource("Accent"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(0),
            AcceptsReturn = true,
            MinWidth = 60,
        };
        Canvas.SetLeft(box, text.Origin.X);
        Canvas.SetTop(box, text.Origin.Y);

        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) { EndTextEdit(commit: true); e.Handled = true; }
            else if (e.Key == Key.Escape) { EndTextEdit(commit: false); e.Handled = true; }
        };
        // Deferred: ending the edit removes the control that is still processing its own focus change.
        box.LostKeyboardFocus += (_, _) => Dispatcher.BeginInvoke(() => EndTextEdit(commit: true));

        _textBox = box;
        Overlay.Children.Add(box);
        box.Focus();
        box.SelectAll();
        SetStatus("Digite o texto. Enter confirma, Shift+Enter quebra linha, Esc cancela.");
    }

    private void EndTextEdit(bool commit)
    {
        if (_textBox is null || _editingText is null) return;

        TextBox box = _textBox;
        TextAnnotation text = _editingText;
        _textBox = null;
        _editingText = null;
        Overlay.Children.Remove(box);

        string? result = commit ? box.Text : (_editingOriginal.Length == 0 ? null : _editingOriginal);
        Surface.FinishText(text, result);
        Surface.Focus();
        UpdateStatus();
    }

    // ------------------------------------------------------------------ commands

    private void OnUndo(object sender, RoutedEventArgs e) => Surface.Undo();
    private void OnRedo(object sender, RoutedEventArgs e) => Surface.Redo();
    private void OnDelete(object sender, RoutedEventArgs e) => Surface.DeleteSelected();
    private void OnSave(object sender, RoutedEventArgs e) => Save();
    private void OnExport(object sender, RoutedEventArgs e) => Export();
    private void OnCopyImage(object sender, RoutedEventArgs e) => CopyImage();

    private bool Save()
    {
        EndTextEdit(commit: true);
        string path = Path.ChangeExtension(_sourcePath, EditorDocument.Extension);
        try
        {
            Surface.Document.Save(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Não foi possível salvar em\n{path}\n\n{ex.Message}", "ShotForge", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        _sourcePath = path;
        _dirty = false;
        UpdateChrome();
        SetStatus($"Projeto salvo: {path}");
        return true;
    }

    private void Export()
    {
        EndTextEdit(commit: true);
        var dialog = new SaveFileDialog
        {
            Title = "Exportar imagem com as marcações",
            Filter = "PNG (*.png)|*.png",
            DefaultExt = ".png",
            InitialDirectory = Path.GetDirectoryName(_sourcePath),
            FileName = Path.GetFileNameWithoutExtension(_sourcePath) + " (anotado).png",
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            File.WriteAllBytes(dialog.FileName, Surface.Flatten().ToPng());
            SetStatus($"Imagem exportada: {dialog.FileName}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Não foi possível gravar o arquivo.\n\n{ex.Message}", "ShotForge", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void CopyImage()
    {
        EndTextEdit(commit: true);
        if (ClipboardHelper.TrySetImage(Surface.Flatten().ToBitmapSource()))
            SetStatus("Imagem copiada para a área de transferência.");
        else
            MessageBox.Show(this,
                ClipboardHelper.LastFailure ?? "A área de transferência está ocupada por outro programa. Tente novamente.",
                "ShotForge", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private async void OnGrabText(object sender, RoutedEventArgs e)
    {
        EndTextEdit(commit: true);

        // OCR reads the untouched capture: arrows and boxes drawn over the text would only confuse it.
        PixelBuffer source = Surface.Document.Base;
        if (Surface.PendingCrop is { Width: >= 4, Height: >= 4 } area)
            source = source.Crop((int)area.X, (int)area.Y, (int)Math.Ceiling(area.Width), (int)Math.Ceiling(area.Height));

        Cursor = Cursors.Wait;
        SetStatus("Reconhecendo texto…");
        try
        {
            string? language = string.IsNullOrWhiteSpace(_settings.OcrLanguage) ? null : _settings.OcrLanguage;
            OcrResult result = await OcrService.RecognizeAsync(source, language);

            bool copied = result.Text.Length > 0 && ClipboardHelper.TrySetText(result.Text);
            string? failure = result.Text.Length > 0 && !copied ? ClipboardHelper.LastFailure : null;
            new TextResultWindow(result, failure) { Owner = this }.Show();
            SetStatus(result.Text.Length == 0
                ? "Nenhum texto encontrado na imagem."
                : copied ? "Texto reconhecido e copiado." : "Texto reconhecido (área de transferência ocupada).");
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(this, ex.Message, "ShotForge — OCR", MessageBoxButton.OK, MessageBoxImage.Warning);
            UpdateStatus();
        }
        finally
        {
            Cursor = null;
        }
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        EndTextEdit(commit: true);
        if (!_dirty) return;

        MessageBoxResult answer = MessageBox.Show(this,
            $"Salvar as alterações em “{Path.GetFileName(_sourcePath)}” antes de fechar?\n\n" +
            "A captura original já está na biblioteca; salvar guarda também as marcações editáveis (.shotx).",
            "ShotForge", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);

        if (answer == MessageBoxResult.Cancel) e.Cancel = true;
        else if (answer == MessageBoxResult.Yes && !Save()) e.Cancel = true;
    }
}

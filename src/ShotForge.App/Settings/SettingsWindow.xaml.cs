using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ShotForge.App.Services;
using ShotForge.Core.Hotkeys;
using ShotForge.Core.Settings;

namespace ShotForge.App.Settings;

/// <summary>
/// Lets the user record a new hotkey for each action by pressing the keys. Changes are validated as they are made and
/// applied (all or nothing) when Save is pressed.
/// </summary>
public partial class SettingsWindow : Window
{
    private static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(0xE8, 0xEA, 0xED));
    private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(0x9A, 0xA0, 0xA6));
    private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(0x4C, 0x8D, 0xFF));
    private static readonly Brush Idle = new SolidColorBrush(Color.FromRgb(0x3F, 0x41, 0x47));
    private static readonly Brush Danger = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x80));
    private static readonly Brush FieldBackground = new SolidColorBrush(Color.FromRgb(0x2B, 0x2D, 0x31));

    private sealed class Row
    {
        public required string Action { get; init; }
        public required TextBox Box { get; init; }
        public required TextBlock Error { get; init; }
    }

    private readonly Func<IReadOnlyDictionary<string, string>, IReadOnlyList<HotkeyBindingFailure>> _apply;
    private readonly Dictionary<string, string> _defaults = new AppSettings().Hotkeys;
    private readonly Dictionary<string, string> _working;
    private readonly Dictionary<string, Row> _rows = new();

    // Actions Windows refused on the last Save attempt. The note stays until the user changes that hotkey.
    private readonly HashSet<string> _inUse = new();

    /// <param name="current">The hotkeys now in effect.</param>
    /// <param name="apply">Registers a complete set, returning what could not be registered (empty on success).</param>
    internal SettingsWindow(
        IReadOnlyDictionary<string, string> current,
        Func<IReadOnlyDictionary<string, string>, IReadOnlyList<HotkeyBindingFailure>> apply)
    {
        InitializeComponent();
        WindowBackdrop.Apply(this);
        _apply = apply;
        _working = HotkeyActions.All.ToDictionary(a => a, a => current.TryGetValue(a, out string? t) ? t : "");

        foreach (string action in HotkeyActions.All) Rows.Children.Add(BuildRow(action));
        Revalidate();
    }

    /// <summary>The saved set. Only valid when the window closed with DialogResult true.</summary>
    public IReadOnlyDictionary<string, string>? Result { get; private set; }

    // ------------------------------------------------------------------ rows

    private UIElement BuildRow(string action)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var label = new TextBlock
        {
            Text = HotkeyActions.Label(action), Foreground = Ink, VerticalAlignment = VerticalAlignment.Center, FontSize = 14,
        };

        var box = new TextBox
        {
            IsReadOnly = true,
            IsReadOnlyCaretVisible = false,
            Cursor = Cursors.Hand,
            Padding = new Thickness(10, 7, 10, 7),
            FontSize = 14,
            Background = FieldBackground,
            BorderBrush = Idle,
            BorderThickness = new Thickness(1),
            VerticalContentAlignment = VerticalAlignment.Center,
            Tag = action,
            ToolTip = "Clique e pressione a combinação de teclas",
        };

        var reset = new Button { Content = "Padrão", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 6, 12, 6), ToolTip = "Voltar ao atalho padrão" };
        var remove = new Button { Content = "Remover", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(12, 6, 12, 6), ToolTip = "Deixar esta ação sem atalho (continua no menu da bandeja)" };

        var error = new TextBlock
        {
            Foreground = Danger, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed,
        };

        var row = new Row { Action = action, Box = box, Error = error };
        _rows[action] = row;

        box.GotKeyboardFocus += (_, _) => { box.BorderBrush = Accent; box.Text = "Pressione as teclas…"; box.Foreground = Muted; };
        box.LostKeyboardFocus += (_, _) => { box.BorderBrush = Idle; ShowCurrent(row); };
        box.PreviewKeyDown += (_, e) => OnRecordKey(row, e);
        box.PreviewKeyUp += (_, e) => OnRecordKeyUp(row, e);
        box.PreviewMouseLeftButtonDown += (_, e) =>
        {
            // A read-only TextBox would select text on click; just take focus so recording starts.
            box.Focus();
            e.Handled = true;
        };

        reset.Click += (_, _) => Set(row, _defaults[action]);
        remove.Click += (_, _) => Set(row, "");

        Grid.SetColumn(label, 0);
        Grid.SetColumn(box, 1);
        Grid.SetColumn(reset, 2);
        Grid.SetColumn(remove, 3);
        Grid.SetRow(error, 1);
        Grid.SetColumn(error, 1);
        Grid.SetColumnSpan(error, 3);
        grid.Children.Add(label);
        grid.Children.Add(box);
        grid.Children.Add(reset);
        grid.Children.Add(remove);
        grid.Children.Add(error);

        ShowCurrent(row);
        return grid;
    }

    private void ShowCurrent(Row row)
    {
        string text = _working[row.Action];
        row.Box.Text = text.Length == 0 ? "Sem atalho" : text;
        row.Box.Foreground = text.Length == 0 ? Muted : Ink;
    }

    private void Set(Row row, string text)
    {
        _working[row.Action] = text;
        _inUse.Remove(row.Action);
        StatusText.Text = "";
        ShowCurrent(row);
        Revalidate();
    }

    // ------------------------------------------------------------------ recording

    private void OnRecordKey(Row row, KeyEventArgs e)
    {
        Key key = e.Key switch
        {
            Key.System => e.SystemKey,         // Alt combinations arrive wrapped as Key.System
            Key.ImeProcessed => e.ImeProcessedKey,
            _ => e.Key,
        };

        RecorderResult result = HotkeyRecorder.Interpret(Keyboard.Modifiers, key);
        if (result.Kind == RecorderKind.PassThrough) return; // plain Tab: keep keyboard navigation, no keyboard trap

        e.Handled = true;
        switch (result.Kind)
        {
            case RecorderKind.Cancel:
                ShowCurrent(row);
                SaveButton.Focus();
                break;
            case RecorderKind.Clear:
                Set(row, "");
                SaveButton.Focus();
                break;
            case RecorderKind.Record:
                Set(row, result.Gesture.ToString());
                break;
            case RecorderKind.ModifiersOnly:
                // Only modifiers held so far: show them so the user sees the combination being built.
                row.Box.Text = result.Preview.Length == 0 ? "Pressione as teclas…" : result.Preview + "…";
                break;
        }
    }

    private void OnRecordKeyUp(Row row, KeyEventArgs e)
    {
        // Windows reports Print Screen only on key release, so a key-down handler would never see it.
        if (e.Key == Key.Snapshot && HotkeyGesture.TryFromKeyEvent(Keyboard.Modifiers, Key.Snapshot, out HotkeyGesture gesture))
        {
            e.Handled = true;
            Set(row, gesture.ToString());
        }
        else if (row.Box.IsKeyboardFocused && Keyboard.Modifiers == ModifierKeys.None && IsModifierKey(e.Key))
        {
            // Every modifier was released without a final key: go back to the prompt.
            row.Box.Text = "Pressione as teclas…";
        }
    }

    private static bool IsModifierKey(Key key) =>
        key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System;

    // ------------------------------------------------------------------ validation & saving

    private void Revalidate()
    {
        IReadOnlyList<HotkeyProblem> problems = HotkeyValidator.Validate(_working);

        foreach (Row row in _rows.Values)
        {
            string? message = problems.FirstOrDefault(p => p.Action == row.Action)?.Message;
            if (message is null && _inUse.Contains(row.Action))
                message = $"“{_working[row.Action]}” já está em uso por outro programa ou reservado pelo Windows. Escolha outra combinação.";

            row.Error.Text = message ?? "";
            row.Error.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
            if (!row.Box.IsKeyboardFocused) row.Box.BorderBrush = message is null ? Idle : Danger;
        }

        SaveButton.IsEnabled = problems.Count == 0;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (HotkeyValidator.Validate(_working).Count > 0) return;

        IReadOnlyList<HotkeyBindingFailure> failures = _apply(_working);
        if (failures.Count == 0)
        {
            Result = new Dictionary<string, string>(_working);
            DialogResult = true;
            return;
        }

        _inUse.Clear();
        foreach (HotkeyBindingFailure failure in failures) _inUse.Add(failure.Action);
        StatusText.Text = "Nada foi alterado: os atalhos anteriores continuam valendo. Corrija os campos marcados e salve de novo.";
        Revalidate();
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private void OnResetAll(object sender, RoutedEventArgs e)
    {
        foreach (Row row in _rows.Values)
        {
            _working[row.Action] = _defaults[row.Action];
            ShowCurrent(row);
        }
        _inUse.Clear();
        StatusText.Text = "";
        Revalidate();
    }
}

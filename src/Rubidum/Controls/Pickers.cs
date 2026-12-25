using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Rubidum.Ui;

/// <summary>Small helpers to build controls in code.</summary>
internal static class Make
{
    public static Style Style(string key) => (Style)Application.Current.FindResource(key);

    public static TextBlock Text(string text, string? style = null, Thickness margin = default)
    {
        var t = new TextBlock { Text = text, Margin = margin, VerticalAlignment = VerticalAlignment.Center };
        if (style is not null)
        {
            t.Style = Style(style);
        }
        return t;
    }

    public static RadioButton Chip(string text, string group, bool on, Action click)
    {
        var chip = new RadioButton { Content = text, GroupName = group, IsChecked = on, Style = Style("Chip") };
        chip.Click += (_, _) => click();
        return chip;
    }

    public static Button Button(string text, Action click, string? style = null, string? tip = null)
    {
        var b = new Button { Content = text, ToolTip = tip };
        if (style is not null)
        {
            b.Style = Style(style);
        }
        if (tip is not null)
        {
            System.Windows.Automation.AutomationProperties.SetName(b, tip);
        }
        b.Click += (_, _) => click();
        return b;
    }

    public static ComboBox Choice<T>(IReadOnlyList<(T Value, string Text)> items, T now, Action<T> changed)
    {
        var box = new ComboBox { ItemsSource = items.Select(i => i.Text).ToList(), SelectedIndex = items.ToList().FindIndex(i => EqualityComparer<T>.Default.Equals(i.Value, now)) };
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0)
            {
                changed(items[box.SelectedIndex].Value);
            }
        };
        return box;
    }
}

/// <summary>Every key there is, by group.</summary>
internal sealed class KeyChips : ScrollViewer
{
    private static int _count;
    private readonly Dictionary<byte, RadioButton> _chips = [];

    public KeyChips()
    {
        var group = $"keys{_count++}";
        var all = new StackPanel();
        foreach (var keys in Keys.All.GroupBy(k => k.Group))
        {
            all.Children.Add(Make.Text(keys.Key, "Note", new Thickness(0, 0, 0, 6)));
            var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var key in keys)
            {
                var name = Keys.IsModifier(key.Code) ? key.Name : key.Label;
                wrap.Children.Add(_chips[key.Code] = Make.Chip(name, group, false, () => Picked?.Invoke(key.Code)));
            }
            all.Children.Add(wrap);
        }
        Content = all;
    }

    public event Action<byte>? Picked;

    public void Select(byte? code)
    {
        foreach (var (key, chip) in _chips)
        {
            chip.IsChecked = key == code;
        }
        if (code is { } c && _chips.TryGetValue(c, out var at))
        {
            at.BringIntoView();
        }
        else
        {
            ScrollToTop();
        }
    }
}

/// <summary>Shows a key; a click lets the user press another one, or pick it from the list.</summary>
internal sealed class KeyBox : Button
{
    private readonly Popup _popup = new() { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Bottom, VerticalOffset = 4 };
    private Capture? _capture;
    private byte _code;

    public KeyBox()
    {
        MinWidth = 72;
        _popup.PlacementTarget = this;
        _popup.Closed += (_, _) => _capture?.Dispose();
        Click += (_, _) => Open();
        Unloaded += (_, _) => _popup.IsOpen = false;
    }

    public event Action<byte>? Picked;

    /// <summary>Whether the key may also be none.</summary>
    public bool CanBeEmpty { get; set; }

    public byte Code
    {
        get => _code;
        set
        {
            _code = value;
            Content = value == 0 ? "не задана" : Keys.IsModifier(value) ? Keys.NameOf(value) : Keys.LabelOf(value);
        }
    }

    private void Open()
    {
        var chips = new KeyChips { Height = 280, Width = 460, Margin = new Thickness(0, 12, 0, 0) };
        chips.Picked += Pick;
        var top = new DockPanel();
        if (CanBeEmpty)
        {
            var none = Make.Button("Убрать", () => Pick(0));
            DockPanel.SetDock(none, Dock.Right);
            top.Children.Add(none);
        }
        top.Children.Add(Make.Text("Нажмите клавишу или выберите из списка", "Heading"));
        _popup.Child = new Border
        {
            Background = (System.Windows.Media.Brush)FindResource("Panel"),
            BorderBrush = (System.Windows.Media.Brush)FindResource("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16),
            Child = new StackPanel { Children = { top, chips } },
        };
        _popup.IsOpen = true;
        chips.Select(_code);
        _capture = new Capture((code, down) =>
        {
            if (down)
            {
                Pick(code);
            }
        });
    }

    private void Pick(byte code)
    {
        _popup.IsOpen = false;
        Code = code;
        Picked?.Invoke(code);
    }
}

/// <summary>A whole number.</summary>
internal sealed class NumberBox : TextBox
{
    private int _value;

    public NumberBox()
    {
        MinWidth = 64;
        TextAlignment = TextAlignment.Right;
        DataObject.AddPastingHandler(this, (_, e) =>
        {
            if (e.DataObject.GetData(DataFormats.UnicodeText) is not string s || !s.Trim().All(char.IsAsciiDigit))
            {
                e.CancelCommand();
            }
        });
    }

    public event Action<int>? Changed;

    public int Least { get; set; }

    public int Most { get; set; } = 60000;

    public int Value
    {
        get => _value;
        set
        {
            _value = Math.Clamp(value, Least, Most);
            Text = _value.ToString();
        }
    }

    protected override void OnPreviewTextInput(TextCompositionEventArgs e) => e.Handled = !e.Text.All(char.IsAsciiDigit);

    protected override void OnTextChanged(TextChangedEventArgs e)
    {
        base.OnTextChanged(e);
        if (int.TryParse(Text, out var v) && Math.Clamp(v, Least, Most) is var ok && ok != _value)
        {
            _value = ok;
            Changed?.Invoke(ok);
        }
    }

    protected override void OnLostFocus(RoutedEventArgs e)
    {
        base.OnLostFocus(e);
        Text = _value.ToString();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key is Key.Up or Key.Down)
        {
            Text = Math.Clamp(_value + (e.Key == Key.Up ? 1 : -1), Least, Most).ToString();
            e.Handled = true;
        }
    }
}

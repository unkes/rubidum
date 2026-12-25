using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace Rubidum.Ui;

public sealed partial class MacrosPage : UserControl, IPage
{
    private static readonly (MacroMode Mode, string Name, string Note)[] ModeTexts =
    [
        (MacroMode.Once, "Один раз", "Нажатие проигрывает макрос один раз, даже если клавишу держать."),
        (MacroMode.Repeat, "Несколько раз", "Нажатие проигрывает макрос заданное число раз."),
        (MacroMode.WhileHeld, "Пока зажата", "Макрос повторяется, пока клавиша зажата, и сразу останавливается, когда её отпустили."),
        (MacroMode.Toggle, "Вкл / выкл", "Первое нажатие запускает повтор, второе останавливает."),
    ];

    private static readonly (Stroke, string)[] Strokes = [(Stroke.Tap, "нажать и отпустить"), (Stroke.Down, "нажать"), (Stroke.Up, "отпустить")];

    private static readonly (MouseButton, string)[] Buttons =
    [
        (MouseButton.Left, "левая кнопка"), (MouseButton.Right, "правая кнопка"), (MouseButton.Middle, "колесо (нажатие)"),
        (MouseButton.Back, "боковая «Назад»"), (MouseButton.Forward, "боковая «Вперёд»"),
    ];

    private readonly Engine _engine;
    private readonly MainWindow _window;
    private Guid _selected;
    private bool _filling;
    private Capture? _recording;

    public MacrosPage(Engine engine, MainWindow window)
    {
        _engine = engine;
        _window = window;
        InitializeComponent();
        foreach (var (mode, name, _) in ModeTexts)
        {
            var b = new RadioButton { Content = name, Tag = mode, GroupName = "modes", Style = Make.Style("Segment") };
            b.Click += (_, _) => Edit(m => m.Mode = mode, rows: false);
            Modes.Children.Add(b);
        }
        Times.Changed += v => Edit(m => m.Times = v, rows: false);
        Pause.Changed += v => Edit(m => m.Pause = v, rows: false);
        engine.Runner.Macros.Changed += () => Dispatcher.BeginInvoke(ShowRunning);
        IsVisibleChanged += (_, _) => _recording?.Dispose();
    }

    private Macro? Current => _engine.Document.FindMacro(_selected);

    public void Refresh()
    {
        _recording?.Dispose();
        var macros = _engine.Document.Macros;
        if (Current is null)
        {
            _selected = macros.FirstOrDefault()?.Id ?? default;
        }
        FillList();
        Editor.Visibility = Current is null ? Visibility.Collapsed : Visibility.Visible;
        Empty.Visibility = Current is null ? Visibility.Visible : Visibility.Collapsed;
        if (Current is { } macro)
        {
            _filling = true;
            NameBox.Text = macro.Name;
            Times.Value = macro.Times;
            Pause.Value = macro.Pause;
            _filling = false;
            ShowMode(macro);
            ShowUse(macro);
            FillSteps(macro);
            ShowRunning();
        }
    }

    internal void Select(Guid macro)
    {
        _selected = macro;
        Refresh();
    }

    private void FillList()
    {
        _filling = true;
        List.Items.Clear();
        foreach (var m in _engine.Document.Macros)
        {
            var line = new StackPanel();
            line.Children.Add(new TextBlock { Text = m.Name, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis });
            line.Children.Add(Make.Text($"{ModeTexts[(int)m.Mode].Name}, шагов: {m.Steps.Count}", "Note"));
            var item = new ListBoxItem { Content = line, Tag = m.Id, IsSelected = m.Id == _selected };
            List.Items.Add(item);
        }
        _filling = false;
    }

    private void ShowMode(Macro macro)
    {
        foreach (RadioButton b in Modes.Children)
        {
            b.IsChecked = (MacroMode)b.Tag == macro.Mode;
        }
        TimesPanel.Visibility = macro.Mode == MacroMode.Repeat ? Visibility.Visible : Visibility.Collapsed;
        PausePanel.Visibility = macro.Mode == MacroMode.Once ? Visibility.Collapsed : Visibility.Visible;
        ModeNote.Text = ModeTexts[(int)macro.Mode].Note;
    }

    private void ShowUse(Macro macro)
    {
        var use = _engine.Data.Profiles
            .SelectMany(p => p.Assignments.Where(a => a.Action is MacroAction m && m.Macro == macro.Id)
                .Select(a => Describe.Key(_engine.Model, a.Layer, a.Key) + (_engine.Data.Profiles.Count > 1 ? $" ({p.Name})" : "")))
            .ToList();
        UsedOn.Text = use.Count == 0 ? "Не назначен ни на одну клавишу. Назначается на странице «Клавиши»." : $"Назначен на: {string.Join(", ", use)}";
    }

    /// <summary>Changes the macro without rebuilding what the user is typing in.</summary>
    private void Edit(Action<Macro> change, bool rows)
    {
        if (_filling || Current is not { } macro)
        {
            return;
        }
        change(macro);
        _engine.Commit();
        FillList();
        ShowMode(macro);
        if (rows)
        {
            FillSteps(macro);
        }
    }

    private void FillSteps(Macro macro)
    {
        Steps.Children.Clear();
        NoSteps.Visibility = macro.Steps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var inside = 0;
        for (var i = 0; i < macro.Steps.Count; i++)
        {
            var step = macro.Steps[i];
            var up = step is KeyStep { Stroke: Stroke.Up } or MouseStep { Stroke: Stroke.Up };
            inside = Math.Max(0, inside - (up ? 1 : 0));
            Steps.Children.Add(Row(macro, i, inside));
            inside += step is KeyStep { Stroke: Stroke.Down } or MouseStep { Stroke: Stroke.Down } ? 1 : 0;
        }
    }

    private UIElement Row(Macro macro, int index, int inside)
    {
        var line = new DockPanel { Margin = new Thickness(0, 0, 0, 6), MinHeight = 32 };
        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(tools, Dock.Right);
        var up = Make.Button("\uE70E", () => Move(index, -1), "Icon", "Выше");
        var down = Make.Button("\uE70D", () => Move(index, 1), "Icon", "Ниже");
        up.IsEnabled = index > 0;
        down.IsEnabled = index < macro.Steps.Count - 1;
        tools.Children.Add(up);
        tools.Children.Add(down);
        tools.Children.Add(Make.Button("\uE711", () => Edit(m => m.Steps.RemoveAt(index), rows: true), "Icon", "Удалить шаг"));
        line.Children.Add(tools);

        var body = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(Math.Min(inside, 4) * 20, 0, 0, 0) };
        switch (macro.Steps[index])
        {
            case KeyStep k:
                Name("Клавиша");
                var key = new KeyBox { Code = k.Code };
                key.Picked += code => Set<KeyStep>(s => s with { Code = code });
                body.Children.Add(key);
                Stroke(k.Stroke, k.Hold, s => Set<KeyStep>(x => x with { Stroke = s }, rows: true), ms => Set<KeyStep>(x => x with { Hold = ms }));
                break;
            case MouseStep m:
                Name("Мышь");
                var button = Make.Choice(Buttons, m.Button, b => Set<MouseStep>(s => s with { Button = b }));
                button.Width = 170;
                body.Children.Add(button);
                Stroke(m.Stroke, m.Hold, s => Set<MouseStep>(x => x with { Stroke = s }, rows: true), ms => Set<MouseStep>(x => x with { Hold = ms }));
                break;
            case WheelStep w:
                Name("Колесо");
                var way = Make.Choice([(1, "вверх"), (-1, "вниз")], Math.Sign(w.Clicks) < 0 ? -1 : 1, sign => Set<WheelStep>(s => new WheelStep(sign * Math.Abs(s.Clicks))));
                way.Width = 110;
                body.Children.Add(way);
                Number("щелчков", Math.Abs(w.Clicks), 1, n => Set<WheelStep>(s => new WheelStep(Math.Sign(s.Clicks) * n)));
                break;
            case DelayStep d:
                Name("Пауза");
                Number("мс", d.Ms, 0, n => Set<DelayStep>(_ => new DelayStep(n)), first: true);
                break;
            case TextStep t:
                Name("Текст");
                var text = new TextBox { Text = t.Text, Width = 380, AcceptsReturn = true, MaxHeight = 90 };
                text.TextChanged += (_, _) => Set<TextStep>(_ => new TextStep(text.Text));
                body.Children.Add(text);
                break;
        }
        line.Children.Add(body);
        return line;

        void Name(string name)
        {
            var t = Make.Text(name, "Note");
            t.Width = 70;
            body.Children.Add(t);
        }

        void Number(string unit, int value, int least, Action<int> changed, bool first = false)
        {
            var box = new NumberBox { Least = least, Value = value, Margin = new Thickness(first ? 0 : 8, 0, 8, 0) };
            box.Changed += changed;
            body.Children.Add(box);
            body.Children.Add(Make.Text(unit, "Note"));
        }

        void Stroke(Stroke stroke, int hold, Action<Stroke> strokeChanged, Action<int> holdChanged)
        {
            var box = Make.Choice(Strokes, stroke, strokeChanged);
            box.Width = 180;
            box.Margin = new Thickness(8, 0, 0, 0);
            body.Children.Add(box);
            if (stroke == Rubidum.Stroke.Tap)
            {
                body.Children.Add(Make.Text("держать", "Note", new Thickness(12, 0, 0, 0)));
                Number("мс", hold, 0, holdChanged);
            }
        }

        void Set<T>(Func<T, MacroStep> change, bool rows = false) where T : MacroStep =>
            Edit(m => m.Steps[index] = change((T)m.Steps[index]), rows);
    }

    private void Move(int index, int by) => Edit(m => (m.Steps[index], m.Steps[index + by]) = (m.Steps[index + by], m.Steps[index]), rows: true);

    private void ShowRunning()
    {
        var on = _engine.Runner.Macros.Running.Contains(_selected);
        TryButton.Content = on ? "Остановить" : "Проверить";
        TryButton.IsEnabled = Current?.Steps.Count > 0;
    }

    private void OnSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling && List.SelectedItem is ListBoxItem { Tag: Guid id } && id != _selected)
        {
            Select(id);
        }
    }

    private void OnName(object sender, TextChangedEventArgs e) => Edit(m => m.Name = NameBox.Text.Trim() is { Length: > 0 } s ? s : "Без названия", rows: false);

    private void OnNew(object sender, RoutedEventArgs e)
    {
        var macro = new Macro { Name = $"Макрос {_engine.Document.Macros.Count + 1}" };
        _engine.Document.Macros.Add(macro);
        _engine.Commit();
        Select(macro.Id);
        NameBox.Focus();
        NameBox.SelectAll();
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if (Current is { } m)
        {
            var copy = new Macro { Name = $"{m.Name}, копия", Mode = m.Mode, Times = m.Times, Pause = m.Pause, Steps = [.. m.Steps] };
            _engine.Document.Macros.Insert(_engine.Document.Macros.IndexOf(m) + 1, copy);
            _engine.Commit();
            Select(copy.Id);
        }
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        if (Current is { } m)
        {
            _window.Change($"Макрос «{m.Name}» удалён, клавиши с ним стали стандартными.", () =>
            {
                _engine.Document.Macros.Remove(m);
                foreach (var p in _engine.Data.Profiles)
                {
                    p.Assignments.RemoveAll(a => a.Action is MacroAction x && x.Macro == m.Id);
                }
            });
        }
    }

    private async void OnTry(object sender, RoutedEventArgs e)
    {
        if (Current is not { } macro)
        {
            return;
        }
        if (_engine.Runner.Macros.Running.Contains(macro.Id))
        {
            _engine.Runner.Macros.Stop(macro.Id);
            return;
        }
        for (var left = 3; left > 0; left--)
        {
            TryButton.Content = $"Через {left}…";
            TryButton.IsEnabled = false;
            await Task.Delay(1000);
        }
        // endless ones only for a moment: there is no key to let go of
        var trial = new Macro { Id = macro.Id, Mode = macro.Mode == MacroMode.Once ? MacroMode.Once : MacroMode.Repeat, Times = macro.Mode == MacroMode.Repeat ? macro.Times : 3, Pause = macro.Pause, Steps = [.. macro.Steps] };
        _engine.Runner.Macros.Press(trial);
        ShowRunning();
    }

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        Edit(m => m.Steps.Add((string)((Button)sender).Tag switch
        {
            "key" => new KeyStep(0x04),
            "delay" => new DelayStep(50),
            "mouse" => new MouseStep(MouseButton.Left),
            "wheel" => new WheelStep(1),
            _ => new TextStep(""),
        }), rows: true);
        StepsScroll.ScrollToEnd();
    }

    private void OnRecord(object sender, RoutedEventArgs e)
    {
        if (_recording is not null)
        {
            _recording.Dispose();
            return;
        }
        var recorder = new MacroRecorder(Pauses.IsChecked == true);
        var into = _selected;
        var start = Stopwatch.GetTimestamp();
        RecordButton.Content = "Остановить запись";
        _recording = new Capture((code, down) =>
        {
            recorder.Add(code, down, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            RecordButton.Content = $"Остановить запись ({recorder.Count})";
        }, () =>
        {
            _recording = null;
            RecordButton.Content = "Записать с клавиатуры";
            if (_engine.Document.FindMacro(into) is { } macro && recorder.Finish() is { Count: > 0 } steps)
            {
                macro.Steps.AddRange(steps);
                _engine.Commit();
                if (into == _selected)
                {
                    FillList();
                    FillSteps(macro);
                    ShowRunning();
                    StepsScroll.ScrollToEnd();
                }
            }
        });
    }
}

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace Rubidum.Ui;

public sealed partial class SwitchesPage : UserControl, IPage
{
    private readonly Engine _engine;
    private readonly MainWindow _window;
    private readonly DispatcherTimer _show = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromSeconds(60) };
    private readonly DispatcherTimer _finish = new() { Interval = TimeSpan.FromMilliseconds(400) }; // the last key may still chatter
    private readonly List<Run> _letters = [];
    private SwitchCheck _check;
    private TypingCheck _typing;
    private SwitchAdvice? _advice;
    private IReadOnlyList<string> _doubled = [];
    private bool _filling;

    public SwitchesPage(Engine engine, MainWindow window)
    {
        _engine = engine;
        _window = window;
        _check = new SwitchCheck();
        _typing = new TypingCheck(engine.Model, _check);
        InitializeComponent();
        Board.Build(engine.Model);
        foreach (var (id, cap) in Board.Caps)
        {
            var legend = Describe.Short(engine, engine.Model.DefaultFor(0, id));
            cap.Legend = _typing.LetterOf(id) is { } letter ? $"{legend} {letter}" : legend;
            cap.IsEnabled = IsSwitch(id);
        }
        foreach (var letter in _typing.Letters)
        {
            var run = new Run(letter.Char == '\n' ? " ↵ " : letter.Char.ToString());
            _letters.Add(run);
            Page.Inlines.Add(run);
            if (letter.Char == '\n' && _letters.Count < _typing.Letters.Count)
            {
                Page.Inlines.Add(new LineBreak());
            }
        }
        AutomationProperties.SetName(Page, TypingCheck.Text);

        engine.SwitchMoved += OnMoved;
        engine.SwitchCheckChanged += OnCheckChanged;
        engine.StatusChanged += ShowButtons;
        _show.Tick += (_, _) => ShowResults();
        _finish.Tick += (_, _) => _engine.StopSwitchCheck();
        _idle.Tick += (_, _) =>
        {
            _engine.StopSwitchCheck();
            _window.Say("Минуту не было нажатий, проверка остановлена. Клавиатура снова печатает.");
        };
        // During a check the keyboard types nothing, so it must not outlast the user's attention.
        window.Deactivated += (_, _) => _engine.StopSwitchCheck();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
            {
                _engine.StopSwitchCheck();
            }
        };
        Unloaded += (_, _) => _engine.StopSwitchCheck();
    }

    private GameSettings Game => _engine.Data.ActiveProfile.Game;

    /// <summary>Keys to try again once everything has been pressed.</summary>
    private List<string> Bad => [.. _typing.Silent.Union(_doubled)];

    public void Refresh()
    {
        _filling = true;
        SwitchName.Text = _engine.Data.Switches;
        _filling = false;
        ShowResults();
    }

    internal bool IsHeldShown(string key) => Board.Caps[key].IsHeld;

    /// <summary>What the user sees of the text: typed, and the letter to type next.</summary>
    internal (int Typed, string Next) TextShown => (_letters.Count(r => r.Foreground == Brush("Text") || r.Foreground == Brush("RubyText")), string.Concat(_letters.Where(r => r.Background is not null).Select(r => r.Text)));

    /// <summary>The knob is not a switch one can change.</summary>
    private static bool IsSwitch(string key) => !key.StartsWith(KeyboardModel.KnobPress, StringComparison.Ordinal);

    private static Brush Brush(string name) => (Brush)Application.Current.FindResource(name);

    private void ShowButtons()
    {
        var connected = _engine.Keyboard.Status.Link == LinkState.Connected;
        var running = _engine.IsCheckWanted;
        var begun = _check.Pressed.Count > 0;
        Main.Content = running ? "Закончить" : !begun ? "Начать проверку" : !_typing.IsDone ? "Продолжить" : Bad.Count > 0 ? "Перепроверить" : "Проверить ещё раз";
        Main.ToolTip = Main.Content is "Перепроверить" ? $"Только {List(Bad)}" : null;
        Main.IsEnabled = connected;
        Again.Visibility = begun && !running && (!_typing.IsDone || Bad.Count > 0) ? Visibility.Visible : Visibility.Collapsed;
        Again.IsEnabled = connected;
        Hint.Text = !connected ? "Для проверки подключите клавиатуру кабелем."
            : running ? "Язык ввода в Windows не важен. Не отключайте кабель: пока идёт проверка, в другие программы ничего не печатается."
            : "Вы наберёте короткий текст и нажмёте остальные клавиши, а rubidum найдёт свитчи, которые молчат или дают двойные нажатия.";
        Typing.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        Summary.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowResults()
    {
        _show.Stop();
        _doubled = _check.Doubled(Game.ReleaseMs, Game.LockMs);
        _advice = _check.Advise(Game.ReleaseMs, Game.LockMs);
        foreach (var (id, cap) in Board.Caps.Where(c => IsSwitch(c.Key)))
        {
            var pressed = _check.Pressed.Contains(id);
            var silent = _typing.Silent.Contains(id);
            var doubled = _doubled.Contains(id);
            cap.IsInherited = !pressed; // pale until its turn comes
            cap.IsPassed = pressed && !doubled && !silent;
            cap.IsChanged = doubled || silent;
            cap.Corner = silent ? "молчит" : doubled ? "двоит" : "";
            cap.IsHeld = _check.IsHeld(id);
            cap.Describe($"{KeyName(id)}: {(silent ? "не отвечает" : doubled ? "двойные нажатия" : pressed ? "работает" : "не проверена")}");
        }
        ShowTyping();
        ShowFindings();
        ShowButtons();
    }

    /// <summary>The text as far as it is typed, then the keys that are not in it.</summary>
    private void ShowTyping()
    {
        var running = _engine.IsCheckWanted;
        var wanted = running ? _typing.Wanted : [];
        foreach (var (id, cap) in Board.Caps)
        {
            cap.IsSelected = wanted.Contains(id);
        }
        if (!running)
        {
            return;
        }

        var text = _typing.Next is not null;
        Task.Text = text ? "Наберите текст" : "Остались эти клавиши. Порядок любой, у каждой указано, сколько раз нажать.";
        Count.Text = $"Проверено {_check.Pressed.Count} из {_engine.Model.Keys.Count}";
        Skip.Content = text ? "Клавиша не отвечает" : "Остальные не отвечают";
        Page.Visibility = text ? Visibility.Visible : Visibility.Collapsed;
        Rest.Visibility = text ? Visibility.Collapsed : Visibility.Visible;
        if (text)
        {
            for (var i = 0; i < _letters.Count; i++)
            {
                var key = _typing.Letters[i].Key;
                var now = i == _typing.Position;
                _letters[i].Background = !now ? null : _typing.IsWrong ? Brush("Ruby") : Brush("Text");
                _letters[i].Foreground = now ? _typing.IsWrong ? Brushes.White : Brush("Back")
                    : i > _typing.Position ? Brush("Faint")
                    : _doubled.Contains(key) || _typing.Silent.Contains(key) ? Brush("RubyText")
                    : Brush("Text");
            }
            return;
        }
        Rest.Children.Clear();
        foreach (var key in _engine.Model.Keys.Select(k => k.Id).Where(_typing.Rest.ContainsKey))
        {
            var left = _typing.Left(key);
            Rest.Children.Add(new Border
            {
                Background = Brush(left == 0 ? "Good" : "Raised"),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(11, 5, 11, 5),
                Margin = new Thickness(0, 0, 6, 6),
                Child = Make.Text(left == 0 ? KeyName(key) : $"{KeyName(key)}  ×{left}"),
            });
        }
    }

    private void ShowFindings()
    {
        Findings.Children.Clear();
        Raise.Visibility = Visibility.Collapsed;
        var all = _engine.Model.Keys;
        var silent = _typing.Silent.ToList();
        var missing = all.Where(k => !_check.Pressed.Contains(k.Id)).Select(k => k.Id).ToList();
        if (missing.Count == all.Count)
        {
            Progress.Text = "Проверка ещё не проводилась";
            return;
        }

        Progress.Text = missing.Count > 0 ? $"Проверено {all.Count - missing.Count} из {all.Count}"
            : _doubled.Count > 0 ? $"Сработали все {all.Count}, но есть двойные нажатия"
            : silent.Count > 0 ? $"Сработали все {all.Count}, но не с первого раза"
            : $"Все {all.Count} работают";
        if (silent.Count > 0)
        {
            Say($"Не отвечают: {List(silent)}. Отключите кабель, выньте свитч и проверьте, не погнулась ли ножка.");
        }
        if (missing.Except(silent).ToList() is { Count: > 0 } untried)
        {
            Say($"Ещё не проверены: {List(untried)}.");
        }
        if (_advice is not { } advice)
        {
            if (missing.Count == 0 && silent.Count == 0)
            {
                Say("Двойных нажатий нет, настройки отклика менять не нужно.");
            }
            return;
        }

        Say($"Двойные нажатия: {List(_doubled)}.");
        if (advice.StillDoubled.Count > 0)
        {
            Say($"Настройками не исправить: {List(advice.StillDoubled)}. Отключите кабель, выньте свитч и выпрямите ножки. Если не поможет, поставьте другой.");
        }
        if (advice.StillDoubled.Count < _doubled.Count)
        {
            if (advice.StillDoubled.Count > 0)
            {
                Say($"Настройка поможет: {List([.. _doubled.Except(advice.StillDoubled)])}.");
            }
            Raise.Content = Offer(advice);
            Raise.Visibility = Visibility.Visible;
        }

        void Say(string text) => Findings.Children.Add(Make.Text(text, null, new Thickness(0, 6, 0, 0)));
    }

    private string Offer(SwitchAdvice advice)
    {
        var parts = new List<string>();
        if (advice.LockMs > Game.LockMs)
        {
            parts.Add($"защиту от двойных нажатий {advice.LockMs:0.0} мс");
        }
        if (advice.ReleaseMs > Game.ReleaseMs)
        {
            parts.Add($"задержку отпускания {advice.ReleaseMs:0.0} мс");
        }
        return $"Поставить {string.Join(" и ", parts)}";
    }

    private string KeyName(string key) => Describe.Key(_engine.Model, 0, key);

    private string List(IReadOnlyList<string> keys)
    {
        const int most = 15;
        var names = string.Join(", ", keys.Take(most).Select(KeyName));
        return keys.Count > most ? $"{names} и ещё {keys.Count - most}" : names;
    }

    private void OnMoved(string key, bool down, double ms)
    {
        if (_check.Add(key, down, ms))
        {
            _typing.Press(key);
        }
        if (Board.Caps.TryGetValue(key, out var cap))
        {
            cap.IsHeld = down;
        }
        ShowTyping();
        _idle.Stop();
        _idle.Start();
        FinishIfDone();
        if (!_show.IsEnabled)
        {
            _show.Start();
        }
    }

    private void FinishIfDone()
    {
        _finish.Stop();
        if (_typing.IsDone && !_check.Pressed.Any(_check.IsHeld))
        {
            _finish.Start();
        }
    }

    private void OnCheckChanged()
    {
        _idle.Stop();
        _finish.Stop();
        if (_engine.IsCheckWanted)
        {
            _idle.Start();
        }
        else
        {
            _check.LetGo(_engine.Now);
            if (_engine.Keyboard.Status.Link != LinkState.Connected)
            {
                _window.Say("Связь с клавиатурой пропала во время проверки. Подключите её кабелем: без этого она может ничего не печатать.");
            }
        }
        ShowResults();
    }

    private void OnMain(object sender, RoutedEventArgs e)
    {
        if (_engine.IsCheckWanted)
        {
            _engine.StopSwitchCheck();
            return;
        }
        if (_typing.IsDone)
        {
            if (Bad.Count == 0)
            {
                StartOver();
            }
            else
            {
                _typing.Again(Bad);
            }
        }
        _engine.StartSwitchCheck();
    }

    private void OnAgain(object sender, RoutedEventArgs e)
    {
        StartOver();
        _engine.StartSwitchCheck();
    }

    private void StartOver()
    {
        _check = new SwitchCheck();
        _typing = new TypingCheck(_engine.Model, _check);
    }

    private void OnSkip(object sender, RoutedEventArgs e)
    {
        _typing.Skip();
        ShowResults();
        FinishIfDone();
    }

    /// <summary>The switches are the same whatever the profile, so all of them get it.</summary>
    private void OnRaise(object sender, RoutedEventArgs e)
    {
        if (_advice is { } advice)
        {
            _window.Change(_engine.Data.Profiles.Count > 1 ? "Настройки отклика изменены во всех профилях." : "Настройки отклика изменены.", () =>
            {
                foreach (var game in _engine.Data.Profiles.Select(p => p.Game))
                {
                    game.ReleaseMs = Math.Max(game.ReleaseMs, advice.ReleaseMs);
                    game.LockMs = Math.Max(game.LockMs, advice.LockMs);
                }
            });
        }
    }

    private void OnSwitchName(object sender, TextChangedEventArgs e)
    {
        if (!_filling)
        {
            _engine.Data.Switches = SwitchName.Text.Trim();
            _engine.Commit();
        }
    }
}

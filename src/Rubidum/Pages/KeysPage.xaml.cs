using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Rubidum.Ui;

public sealed partial class KeysPage : UserControl, IPage
{
    private enum Kind
    {
        Key,
        Media,
        Shortcut,
        Macro,
        Launch,
        Text,
        Profile,
        Board,
        Same,
        Off,
    }

    private static readonly Dictionary<Kind, string> KindNames = new()
    {
        [Kind.Key] = "Клавиша",
        [Kind.Media] = "Медиа и система",
        [Kind.Shortcut] = "Сочетание клавиш",
        [Kind.Macro] = "Макрос",
        [Kind.Launch] = "Открыть программу",
        [Kind.Text] = "Набрать текст",
        [Kind.Profile] = "Сменить профиль",
        [Kind.Board] = "Функция клавиатуры",
        [Kind.Same] = "То же, что без Fn",
        [Kind.Off] = "Отключить",
    };

    private static readonly (string Name, byte[] Keys)[] Presets =
    [
        ("Копировать", [0xE0, 0x06]), ("Вставить", [0xE0, 0x19]), ("Вырезать", [0xE0, 0x1B]), ("Отменить", [0xE0, 0x1D]), ("Сохранить", [0xE0, 0x16]),
        ("Снимок области", [0xE1, 0xE3, 0x16]), ("Буфер обмена", [0xE3, 0x19]), ("Рабочий стол", [0xE3, 0x07]), ("Проводник", [0xE3, 0x08]),
        ("Диспетчер задач", [0xE0, 0xE1, 0x29]), ("Закрыть окно", [0xE2, 0x3D]), ("Закрыть вкладку", [0xE0, 0x1A]), ("Вернуть вкладку", [0xE0, 0xE1, 0x17]),
        ("Сменить язык", [0xE3, 0x2C]), ("Эмодзи", [0xE3, 0x37]),
    ];

    private readonly Engine _engine;
    private readonly MainWindow _window;
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private readonly Dictionary<byte, CheckBox> _mods = [];
    private List<(string Name, string Path)>? _apps;
    private int _layer;
    private string? _key;
    private Kind _kind;
    private bool _reading;
    private Capture? _capture;

    public KeysPage(Engine engine, MainWindow window)
    {
        _engine = engine;
        _window = window;
        InitializeComponent();
        Board.Build(engine.Model);
        Board.KeyClicked += Select;

        for (var i = 0; i < engine.Model.Layers.Count; i++)
        {
            var layer = i;
            var button = new RadioButton { Content = engine.Model.Layers[i], GroupName = "layers", IsChecked = i == 0, Style = Make.Style("Segment") };
            button.Checked += (_, _) =>
            {
                _layer = layer;
                if (_key is not null && !_engine.Model.HasKey(layer, _key))
                {
                    _key = null;
                }
                ShowKind();
                Refresh();
            };
            Layers.Children.Add(button);
        }
        foreach (var (kind, name) in KindNames)
        {
            var button = new RadioButton { Content = name, Tag = kind, GroupName = "kinds", Style = Make.Style("Kind") };
            button.Click += (_, _) =>
            {
                _kind = kind;
                RefreshEditor();
            };
            Kinds.Children.Add(button);
        }

        KeyEditor.Picked += code => Assign(new KeyAction(code));
        foreach (var code in (byte[])[Keys.LeftCtrl, Keys.LeftShift, Keys.LeftAlt, Keys.LeftWin])
        {
            _mods[code] = new CheckBox { Content = Keys.LabelOf(code), Margin = new Thickness(0, 6, 14, 6) };
            _mods[code].Click += (_, _) => ShortcutChanged();
            ShortcutMods.Children.Add(_mods[code]);
        }
        ShortcutKey.Code = 0;
        ShortcutKey.Picked += _ => ShortcutChanged();
        foreach (var (name, keys) in Presets)
        {
            var action = new ShortcutAction(keys);
            var button = Make.Button(name, () => Assign(action), tip: action.Label);
            button.Margin = new Thickness(0, 0, 6, 6);
            ShortcutPresets.Children.Add(button);
        }

        _watch.Tick += async (_, _) => await ShowHeldAsync();
        IsVisibleChanged += (_, _) => _watch.IsEnabled = IsVisible;
        Unloaded += (_, _) => _capture?.Dispose();
    }

    private Profile Profile => _engine.Data.ActiveProfile;

    private KeyFunction Now => Profile.Find(_layer, _key!)?.Action ?? _engine.Model.DefaultFor(_layer, _key!);

    public void Refresh()
    {
        var model = _engine.Model;
        foreach (var (id, cap) in Board.Caps)
        {
            var there = model.HasKey(_layer, id);
            var assignment = there ? Profile.Find(_layer, id) : null;
            var action = assignment?.Action ?? model.DefaultFor(there ? _layer : 0, id);
            var shown = action is SameAsBaseAction ? Profile.Find(0, id)?.Action ?? model.DefaultFor(0, id) : action;
            cap.Legend = Describe.Short(_engine, shown);
            cap.IsChanged = assignment is not null;
            cap.IsInherited = action is SameAsBaseAction;
            cap.Corner = assignment is null ? "" : Describe.Short(_engine, model.DefaultFor(0, id));
            cap.IsSelected = id == _key;
            cap.IsEnabled = there;
            var text = $"{Describe.Key(model, _layer, id)}: {Describe.Long(_engine, action)}";
            cap.ToolTip = text;
            cap.Describe(text);
        }
        Board.InvalidateMeasure();
        var changed = Profile.Assignments.Count;
        Summary.Text = changed == 0 ? "Все клавиши как с завода" : $"Изменено клавиш: {changed}";
        ResetAll.IsEnabled = changed > 0;
        RefreshEditor();
    }

    /// <summary>Opens a key as if it had been clicked.</summary>
    internal void Select(string key)
    {
        _key = key;
        ShowKind();
        Refresh();
    }

    internal bool IsHeldShown(string key) => Board.Caps[key].IsHeld;

    internal void SelectLayer(int layer) => ((RadioButton)Layers.Children[layer]).IsChecked = true;

    internal void Assign(KeyFunction? action)
    {
        if (_key is null)
        {
            return;
        }
        var before = _engine.Snapshot();
        Profile.Set(_engine.Model, _layer, _key, action);
        _engine.Commit();
        ShowKind();
        Refresh();
        if (!FnReachable())
        {
            _window.Say("В профиле не осталось клавиши Fn, поэтому второй слой недоступен.", () => _engine.Replace(Store.Parse(before)));
        }
    }

    private bool FnReachable() => _engine.Model.Keys.Any(k => (Profile.Find(0, k.Id)?.Action ?? _engine.Model.DefaultFor(0, k.Id)) is BoardAction { Function: BoardFunction.Fn });

    private void ShowKind()
    {
        if (_key is null)
        {
            return;
        }
        _kind = Now switch
        {
            KeyAction => Kind.Key,
            MediaAction => Kind.Media,
            ShortcutAction => Kind.Shortcut,
            MacroAction => Kind.Macro,
            LaunchAction => Kind.Launch,
            TextAction => Kind.Text,
            ProfileAction => Kind.Profile,
            BoardAction => Kind.Board,
            SameAsBaseAction => Kind.Key,
            _ => Kind.Off,
        };
    }

    private void RefreshEditor()
    {
        _capture?.Dispose();
        var on = _key is not null;
        Nothing.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        foreach (UIElement e in ((Grid)Nothing.Parent).Children)
        {
            if (e != Nothing)
            {
                e.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            }
        }
        if (!on)
        {
            return;
        }
        var assignment = Profile.Find(_layer, _key!);
        var now = Now;
        KeyTitle.Text = Describe.Key(_engine.Model, _layer, _key!);
        KeyNow.Text = $"Сейчас: {Describe.Long(_engine, now)}";
        Restore.IsEnabled = assignment is not null;
        foreach (RadioButton b in Kinds.Children)
        {
            b.IsChecked = (Kind)b.Tag == _kind;
            b.Visibility = (Kind)b.Tag == Kind.Same && (_layer == 0 || _engine.Model.DefaultFor(_layer, _key!) is SameAsBaseAction) ? Visibility.Collapsed : Visibility.Visible;
        }
        RefreshWireless(assignment);
        FrameworkElement[] editors = [KeyEditor, MediaEditor, ShortcutEditor, MacroEditor, LaunchEditor, TextEditor, ProfileEditor, BoardEditor, OffEditor, OffEditor];
        foreach (var e in editors)
        {
            e.Visibility = e == editors[(int)_kind] ? Visibility.Visible : Visibility.Collapsed;
        }
        switch (_kind)
        {
            case Kind.Key:
                KeyEditor.Select((now as KeyAction)?.Code);
                break;
            case Kind.Media:
                Fill(MediaChips, _engine.Model.Media.Select(m => (Names.Of(m), (KeyFunction)new MediaAction(m))));
                break;
            case Kind.Shortcut:
                var keys = (now as ShortcutAction)?.Keys ?? [];
                foreach (var (code, box) in _mods)
                {
                    box.IsChecked = keys.Contains(code);
                }
                ShortcutKey.Code = keys.FirstOrDefault(k => !_mods.ContainsKey(k));
                ShortcutChanged();
                break;
            case Kind.Macro:
                Fill(MacroChips, _engine.Document.Macros.Select(m => (m.Name, (KeyFunction)new MacroAction(m.Id))));
                EditMacro.IsEnabled = now is MacroAction;
                break;
            case Kind.Launch:
                LaunchTarget.Text = (now as LaunchAction)?.Target ?? "";
                LaunchArguments.Text = (now as LaunchAction)?.Arguments ?? "";
                _ = ShowAppsAsync();
                break;
            case Kind.Text:
                TextValue.Text = (now as TextAction)?.Text ?? "";
                break;
            case Kind.Profile:
                Fill(ProfileChips, _engine.Data.Profiles.Select(p => (p.Name, (KeyFunction)new ProfileAction(p.Id))));
                break;
            case Kind.Board:
                FillFunctions(now);
                break;
            case Kind.Same:
                OffNote.Text = "С зажатым Fn клавиша будет делать то же, что и без него.";
                OffApply.Content = "Сделать как без Fn";
                OffApply.IsEnabled = now is not SameAsBaseAction;
                break;
            case Kind.Off:
                OffNote.Text = "Клавиша перестанет что-либо делать. Удобно, если она мешает в игре.";
                OffApply.Content = "Отключить клавишу";
                OffApply.IsEnabled = now is not DisabledAction;
                break;
        }
    }

    private void RefreshWireless(Assignment? assignment)
    {
        HostPanel.Visibility = assignment?.Action is HostAction ? Visibility.Visible : Visibility.Collapsed;
        if (assignment is null)
        {
            return;
        }
        var on = assignment.Slot is not null;
        var total = _engine.Model.SpareCodes.Count;
        var free = total - Profile.SlotsUsed;
        Wireless.IsChecked = on;
        Wireless.IsEnabled = on || free > 0;
        WirelessNote.Text = "Действие выполняет rubidum, поэтому он должен быть запущен. " + (on || free > 0
            ? $"По радио и Bluetooth может работать до {total} таких клавиш, занято {Profile.SlotsUsed}."
            : $"По радио и Bluetooth уже работают {total} клавиш, больше нельзя. Эта сработает только по кабелю.");
    }

    private void Fill(Panel panel, IEnumerable<(string Text, KeyFunction Action)> items)
    {
        panel.Children.Clear();
        var now = Now;
        foreach (var (text, action) in items)
        {
            panel.Children.Add(Make.Chip(text, panel.Name, action.Equals(now), () => Assign(action)));
        }
        if (panel.Children.Count == 0)
        {
            panel.Children.Add(Make.Text("Макросов пока нет.", "Note"));
        }
    }

    private void FillFunctions(KeyFunction now)
    {
        BoardChips.Children.Clear();
        foreach (var f in _engine.Model.Functions)
        {
            var row = new DockPanel();
            var chip = Make.Chip(Names.Of(f), "functions", now is BoardAction b && b.Function == f, () => Assign(new BoardAction(f)));
            chip.Width = 160;
            row.Children.Add(chip);
            row.Children.Add(Make.Text(f switch
            {
                BoardFunction.Fn => "пока зажата, работает второй слой",
                BoardFunction.Socd => "включает и выключает Snap Tap",
                BoardFunction.WinLock => "клавиша Win не сработает случайно в игре",
                BoardFunction.Pair => "искать новое устройство по Bluetooth или приёмник",
                BoardFunction.Defaults => "заводская раскладка до следующей записи из rubidum",
                _ => "перейти на это устройство; ещё одно нажатие подключает новое",
            }, "Note", new Thickness(6, 0, 0, 6)));
            BoardChips.Children.Add(row);
        }
    }

    private void ShortcutChanged()
    {
        ShortcutApply.IsEnabled = Shortcut() is { Keys.Count: > 0 } s && !s.Equals(Now);
    }

    private ShortcutAction Shortcut() =>
        new([.. _mods.Where(m => m.Value.IsChecked == true).Select(m => m.Key), .. ShortcutKey.Code == 0 ? Array.Empty<byte>() : [ShortcutKey.Code]]);

    private void OnShortcutRecord(object sender, RoutedEventArgs e)
    {
        if (_capture is not null)
        {
            _capture.Dispose();
            return;
        }
        ShortcutRecord.Content = "Нажмите сочетание…";
        var held = new List<byte>();
        _capture = new Capture((code, down) =>
        {
            if (!down)
            {
                if (held.Count > 0)
                {
                    _capture?.Dispose(); // the first key let go ends it
                }
                return;
            }
            if (held.Contains(code))
            {
                return;
            }
            held.Add(code);
            foreach (var (mod, box) in _mods)
            {
                box.IsChecked = held.Exists(h => Keys.IsModifier(h) && h % 4 == mod % 4);
            }
            ShortcutKey.Code = held.FindLast(h => !Keys.IsModifier(h));
            ShortcutChanged();
        }, () =>
        {
            _capture = null;
            ShortcutRecord.Content = "Записать";
        });
    }

    private void OnShortcutApply(object sender, RoutedEventArgs e) => Assign(Shortcut());

    private void OnNewMacro(object sender, RoutedEventArgs e)
    {
        var macro = new Macro { Name = $"Макрос {_engine.Document.Macros.Count + 1}" };
        _engine.Document.Macros.Add(macro);
        Assign(new MacroAction(macro.Id));
        ((MacrosPage)_window.Go("Макросы")).Select(macro.Id);
    }

    private void OnEditMacro(object sender, RoutedEventArgs e)
    {
        if (Now is MacroAction m)
        {
            ((MacrosPage)_window.Go("Макросы")).Select(m.Macro);
        }
    }

    private void OnBrowseFile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Что открывать", Filter = "Программы|*.exe;*.lnk;*.bat;*.cmd|Все файлы|*.*" };
        if (dialog.ShowDialog(_window) == true)
        {
            LaunchTarget.Text = dialog.FileName;
        }
    }

    private void OnBrowseFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Какую папку открывать" };
        if (dialog.ShowDialog(_window) == true)
        {
            LaunchTarget.Text = dialog.FolderName;
        }
    }

    private void OnLaunchApply(object sender, RoutedEventArgs e)
    {
        if (LaunchTarget.Text.Trim() is { Length: > 0 } target)
        {
            Assign(new LaunchAction(target, LaunchArguments.Text.Trim()));
        }
    }

    private async Task ShowAppsAsync()
    {
        _apps ??= await Task.Run(StartMenu);
        AppChips.Children.Clear();
        var filter = AppFilter.Text.Trim();
        foreach (var (name, path) in _apps.Where(a => a.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)).Take(120))
        {
            AppChips.Children.Add(Make.Chip(name, "apps", Now is LaunchAction l && l.Target == path, () => Assign(new LaunchAction(path))));
        }
    }

    private static List<(string, string)> StartMenu()
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        return [.. ((Environment.SpecialFolder[])[Environment.SpecialFolder.CommonStartMenu, Environment.SpecialFolder.StartMenu])
            .Select(Environment.GetFolderPath)
            .Where(Directory.Exists)
            .SelectMany(f => Directory.EnumerateFiles(f, "*.lnk", options))
            .Select(p => (Name: Path.GetFileNameWithoutExtension(p), Path: p))
            .Where(p => !((string[])["uninstall", "удал", "деинсталл"]).Any(w => p.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
            .DistinctBy(p => p.Name)
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private void OnAppFilter(object sender, TextChangedEventArgs e) => _ = ShowAppsAsync();

    private void OnTextApply(object sender, RoutedEventArgs e)
    {
        if (TextValue.Text.Length > 0)
        {
            Assign(new TextAction(TextValue.Text));
        }
    }

    private void OnOffApply(object sender, RoutedEventArgs e) => Assign(_kind == Kind.Same ? new SameAsBaseAction() : new DisabledAction());

    private void OnRestore(object sender, RoutedEventArgs e) => Assign(null);

    private void OnWireless(object sender, RoutedEventArgs e)
    {
        if (Profile.Find(_layer, _key!) is { } assignment)
        {
            if (!Profile.SetWireless(_engine.Model, assignment, Wireless.IsChecked == true) || (Wireless.IsChecked == false && assignment.Slot is not null))
            {
                _window.Say("На этой клавише два действия, с Fn и без. Клавиатура различает их, только если одно из них работает и по радио.");
            }
            _engine.Commit();
            Refresh();
        }
    }

    private void OnResetAll(object sender, RoutedEventArgs e) =>
        _window.Change($"Клавиши профиля «{Profile.Name}» сброшены.", () => Profile.Assignments.Clear());

    /// <summary>Only while this window is the one in use: at any other time the keyboard has better things to do.</summary>
    private async Task ShowHeldAsync()
    {
        if (_reading)
        {
            return;
        }
        _reading = true;
        var held = _window.IsActive ? await _engine.Keyboard.ReadKeysAsync() ?? [] : [];
        foreach (var (id, cap) in Board.Caps)
        {
            cap.IsHeld = held.Contains(id);
        }
        _reading = false;
    }
}

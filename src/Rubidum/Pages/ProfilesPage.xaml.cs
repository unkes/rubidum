using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Rubidum.Ui;

public sealed partial class ProfilesPage : UserControl, IPage
{
    private const string AddRunning = "Добавить из запущенных";

    private readonly Engine _engine;
    private readonly MainWindow _window;
    private bool _filling;

    public ProfilesPage(Engine engine, MainWindow window)
    {
        _engine = engine;
        _window = window;
        InitializeComponent();
    }

    private Profile Current => _engine.Data.ActiveProfile;

    public void Refresh()
    {
        _filling = true;
        FillList();
        NameBox.Text = Current.Name;
        Contents.Text = $"Изменено клавиш: {Current.Assignments.Count}. SOCD {(Current.Game.Socd ? "включён" : "выключен")}, блокировка Win {(Current.Game.WinLock ? "включена" : "выключена")}.";
        Delete.IsEnabled = _engine.Data.Profiles.Count > 1;
        Automatic.IsChecked = _engine.Document.Options.SwitchProfiles;
        Programs.Children.Clear();
        foreach (var program in Current.Programs)
        {
            var remove = Make.Button("\uE711", () =>
            {
                Current.Programs.Remove(program);
                _engine.Commit();
                Refresh();
            }, "Icon", $"Убрать {program}");
            Programs.Children.Add(new Border
            {
                Background = (System.Windows.Media.Brush)FindResource("Raised"),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 0, 0, 0),
                Margin = new Thickness(0, 0, 8, 8),
                Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { Make.Text(program), remove } },
            });
        }
        if (Current.Programs.Count == 0)
        {
            Programs.Children.Add(Make.Text("Программы не выбраны: профиль включается вручную.", "Note"));
        }
        Running.ItemsSource = new[] { AddRunning };
        Running.SelectedIndex = 0;
        _filling = false;
    }

    private void FillList()
    {
        List.Items.Clear();
        foreach (var p in _engine.Data.Profiles)
        {
            var line = new StackPanel();
            line.Children.Add(new TextBlock { Text = p.Name, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis });
            line.Children.Add(Make.Text(p.Programs.Count == 0 ? "вручную" : string.Join(", ", p.Programs), "Note"));
            List.Items.Add(new ListBoxItem { Content = line, Tag = p.Id, IsSelected = p == Current });
        }
    }

    private void Add(Profile profile)
    {
        _engine.Data.Profiles.Add(profile);
        _engine.Select(profile.Id);
        NameBox.Focus();
        NameBox.SelectAll();
    }

    private void AddProgram(string name)
    {
        foreach (var p in _engine.Data.Profiles)
        {
            p.Programs.RemoveAll(x => x.Equals(name, StringComparison.OrdinalIgnoreCase)); // a program has one profile
        }
        Current.Programs.Add(name);
        _engine.Commit();
        Refresh();
    }

    private void OnSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling && List.SelectedItem is ListBoxItem { Tag: Guid id })
        {
            _engine.Select(id);
        }
    }

    private void OnNew(object sender, RoutedEventArgs e) => Add(new Profile { Name = $"Профиль {_engine.Data.Profiles.Count + 1}" });

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        var copy = JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(Current, Store.Json), Store.Json)!;
        copy.Id = Guid.NewGuid();
        copy.Name = $"{Current.Name}, копия";
        copy.Programs = [];
        Add(copy);
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        var gone = Current;
        _window.Change($"Профиль «{gone.Name}» удалён.", () =>
        {
            _engine.Data.Profiles.Remove(gone);
            foreach (var p in _engine.Data.Profiles)
            {
                p.Assignments.RemoveAll(a => a.Action is ProfileAction x && x.Profile == gone.Id);
            }
            _engine.Data.Active = _engine.Data.Profiles[0].Id;
        });
    }

    private void OnName(object sender, TextChangedEventArgs e)
    {
        if (!_filling)
        {
            Current.Name = NameBox.Text.Trim() is { Length: > 0 } s ? s : "Без названия";
            _engine.Commit();
            _filling = true;
            FillList();
            _filling = false;
            _window.RefreshTop();
        }
    }

    private void OnAutomatic(object sender, RoutedEventArgs e)
    {
        _engine.Document.Options.SwitchProfiles = Automatic.IsChecked == true;
        _engine.Commit();
    }

    private void OnRunningOpened(object? sender, EventArgs e)
    {
        var me = Environment.ProcessId;
        var names = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                if (p.Id != me && p.MainWindowHandle != 0)
                {
                    names.Add(p.ProcessName + ".exe");
                }
            }
        }
        _filling = true;
        Running.ItemsSource = new[] { AddRunning }.Concat(names).ToList();
        Running.SelectedIndex = 0;
        _filling = false;
    }

    private void OnRunningPicked(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling && Running.SelectedIndex > 0)
        {
            AddProgram((string)Running.SelectedItem);
        }
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Для какой программы этот профиль", Filter = "Программы|*.exe" };
        if (dialog.ShowDialog(_window) == true)
        {
            AddProgram(Path.GetFileName(dialog.FileName));
        }
    }
}

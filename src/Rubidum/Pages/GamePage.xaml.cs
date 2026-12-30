using System.Windows;
using System.Windows.Controls;

namespace Rubidum.Ui;

public sealed partial class GamePage : UserControl, IPage
{
    private readonly Engine _engine;
    private bool _filling;

    public GamePage(Engine engine)
    {
        _engine = engine;
        _filling = true;
        InitializeComponent();
        _filling = false;
        foreach (var (mode, name) in ((SocdMode, string)[])[(SocdMode.LastWins, "Работает последняя"), (SocdMode.Neutral, "Не работает ни одна")])
        {
            var b = new RadioButton { Content = name, Tag = mode, GroupName = "socd", Style = Make.Style("Segment") };
            b.Click += (_, _) => Edit(g => g.SocdMode = mode);
            Modes.Children.Add(b);
        }
        for (var i = 0; i < engine.Model.SocdPairs; i++)
        {
            var pair = i;
            var first = new KeyBox { CanBeEmpty = true };
            var second = new KeyBox { CanBeEmpty = true };
            first.Picked += code => Edit(g => SetPair(g, pair, p => p with { First = code }));
            second.Picked += code => Edit(g => SetPair(g, pair, p => p with { Second = code }));
            Pairs.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 28, 8),
                Children = { first, Make.Text("и", "Note", new Thickness(8, 0, 8, 0)), second },
            });
        }
    }

    private GameSettings Game => _engine.Data.ActiveProfile.Game;

    public void Refresh()
    {
        _filling = true;
        var g = Game;
        Socd.IsChecked = g.Socd;
        WinLock.IsChecked = g.WinLock;
        foreach (RadioButton b in Modes.Children)
        {
            b.IsChecked = (SocdMode)b.Tag == g.SocdMode;
        }
        for (var i = 0; i < Pairs.Children.Count; i++)
        {
            var pair = i < g.SocdPairs.Count ? g.SocdPairs[i] : new SocdPair(0, 0);
            var boxes = ((StackPanel)Pairs.Children[i]).Children;
            ((KeyBox)boxes[0]).Code = pair.First;
            ((KeyBox)boxes[2]).Code = pair.Second;
        }
        Release.Value = Math.Round(g.ReleaseMs / GameSettings.StepMs);
        Lock.Value = Math.Round(g.LockMs / GameSettings.StepMs);
        ShowTimes();
        _filling = false;
    }

    private static void SetPair(GameSettings g, int index, Func<SocdPair, SocdPair> change)
    {
        while (g.SocdPairs.Count <= index)
        {
            g.SocdPairs.Add(new SocdPair(0, 0));
        }
        g.SocdPairs[index] = change(g.SocdPairs[index]);
    }

    private void Edit(Action<GameSettings> change)
    {
        change(Game);
        _engine.Commit();
        Refresh();
    }

    private void ShowTimes()
    {
        ReleaseText.Text = $"{Game.ReleaseMs:0.0} мс";
        LockText.Text = $"{Game.LockMs:0.0} мс";
        var usual = new GameSettings();
        Usual.IsEnabled = Math.Abs(Game.ReleaseMs - usual.ReleaseMs) > 0.01 || Math.Abs(Game.LockMs - usual.LockMs) > 0.01;
    }

    private void OnSocd(object sender, RoutedEventArgs e) => Edit(g => g.Socd = Socd.IsChecked == true);

    private void OnWinLock(object sender, RoutedEventArgs e) => Edit(g => g.WinLock = WinLock.IsChecked == true);

    private void OnTimes(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_filling)
        {
            Game.ReleaseMs = Math.Round(Release.Value * GameSettings.StepMs, 1);
            Game.LockMs = Math.Round(Lock.Value * GameSettings.StepMs, 1);
            _engine.Commit();
            ShowTimes();
        }
    }

    private void OnUsual(object sender, RoutedEventArgs e) => Edit(g => (g.ReleaseMs, g.LockMs) = (new GameSettings().ReleaseMs, new GameSettings().LockMs));
}

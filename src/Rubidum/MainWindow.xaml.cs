using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Rubidum.Ui;

internal interface IPage
{
    /// <summary>Shows the document as it is now.</summary>
    void Refresh();
}

public sealed partial class MainWindow : Window
{
    private readonly Engine _engine;
    private readonly DispatcherTimer _look = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromSeconds(12) };
    private readonly Dictionary<string, Lazy<UserControl>> _pages;
    private Action? _undo;
    private bool _filling;

    public MainWindow(Engine engine)
    {
        _engine = engine;
        InitializeComponent();
        _pages = new()
        {
            ["Клавиши"] = new(() => new KeysPage(engine, this)),
            ["Макросы"] = new(() => new MacrosPage(engine, this)),
            ["Игра"] = new(() => new GamePage(engine)),
            ["Свитчи"] = new(() => new SwitchesPage(engine, this)),
            ["Профили"] = new(() => new ProfilesPage(engine, this)),
            ["Настройки"] = new(() => new SettingsPage(engine, this)),
        };
        foreach (var name in _pages.Keys)
        {
            var tab = new RadioButton { Content = name, Style = (Style)FindResource("Tab"), GroupName = "tabs" };
            tab.Checked += (_, _) => Show(name);
            Tabs.Children.Add(tab);
        }
        Go("Клавиши");

        engine.StatusChanged += RefreshStatus;
        engine.ProfileChanged += Refresh;
        engine.Problem += text => Say(text);
        foreach (var problem in engine.Problems)
        {
            Say(problem);
        }
        engine.Problems.Clear();

        _look.Tick += async (_, _) => await _engine.LookAtKeyboardAsync();
        _hide.Tick += (_, _) => CloseMessage();
        IsVisibleChanged += (_, _) =>
        {
            _look.IsEnabled = IsVisible;
            Refresh();
        };
        Refresh();
    }

    /// <summary>Opens a page by its name.</summary>
    internal UserControl Go(string name)
    {
        foreach (RadioButton tab in Tabs.Children)
        {
            if ((string)tab.Content == name)
            {
                tab.IsChecked = true;
            }
        }
        return _pages[name].Value;
    }

    /// <summary>A line at the bottom, with a way back if there is one.</summary>
    internal void Say(string text, Action? undo = null)
    {
        _undo = undo;
        MessageText.Text = text;
        MessageButton.Content = "Вернуть";
        MessageButton.Visibility = undo is null ? Visibility.Collapsed : Visibility.Visible;
        Message.Visibility = Visibility.Visible;
        _hide.Stop();
        _hide.Start();
    }

    /// <summary>Changes the document in a way that can be taken back.</summary>
    internal void Change(string done, Action change)
    {
        var before = _engine.Snapshot();
        change();
        _engine.Commit();
        Refresh();
        Say(done, () => _engine.Replace(Store.Parse(before)));
    }

    internal void Refresh()
    {
        RefreshTop();
        (Page.Child as IPage)?.Refresh();
    }

    /// <summary>The line with the tabs: profiles and the state of the keyboard.</summary>
    internal void RefreshTop()
    {
        _filling = true;
        ProfileBox.ItemsSource = _engine.Data.Profiles.Select(p => p.Name).ToList();
        ProfileBox.SelectedIndex = _engine.Data.Profiles.IndexOf(_engine.Data.ActiveProfile);
        _filling = false;
        RefreshStatus();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var window = new WindowInteropHelper(this).Handle;
        Set(20, 1);                // dark frame
        Set(35, 0x00_14_13_15);    // title bar, as BGR
        Set(36, 0x00_E4_E7_ED);    // its text

        void Set(int what, int value) => DwmSetWindowAttribute(window, what, ref value, 4);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    private void Show(string name)
    {
        var page = _pages[name].Value;
        Page.Child = page;
        ((IPage)page).Refresh();
    }

    private void RefreshStatus()
    {
        var current = _engine.Current;
        Status.Text = _engine.Keyboard.Status.Link switch
        {
            LinkState.Connected when current != _engine.Data.ActiveProfile => $"{_engine.Model.Name}: сейчас действует «{current.Name}»",
            LinkState.Connected => $"{_engine.Model.Name}, по кабелю",
            LinkState.Wireless => "Кабель не подключён: изменения запишутся, когда подключите",
            LinkState.OtherFirmware => "На клавиатуре другая прошивка, нужна AULA F75 Lite",
            LinkState.Failed => _engine.Keyboard.Status.Problem,
            _ => "Клавиатура не найдена",
        };
    }

    private void OnProfile(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling && ProfileBox.SelectedIndex >= 0)
        {
            _engine.Select(_engine.Data.Profiles[ProfileBox.SelectedIndex].Id);
        }
    }

    private void OnMessageButton(object sender, RoutedEventArgs e)
    {
        var undo = _undo;
        CloseMessage();
        undo?.Invoke();
    }

    private void OnMessageClosed(object sender, RoutedEventArgs e) => CloseMessage();

    private void CloseMessage()
    {
        _hide.Stop();
        _undo = null;
        Message.Visibility = Visibility.Collapsed;
    }
}

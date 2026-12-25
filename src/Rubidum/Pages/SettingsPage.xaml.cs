using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Rubidum.Ui;

public sealed partial class SettingsPage : UserControl, IPage
{
    private const string Kind = "Настройки rubidum|*.json";

    private readonly Engine _engine;
    private readonly MainWindow _window;

    public SettingsPage(Engine engine, MainWindow window)
    {
        _engine = engine;
        _window = window;
        InitializeComponent();
        engine.StatusChanged += ShowDevice;
        About.Text = $"rubidum {typeof(SettingsPage).Assembly.GetName().Version?.ToString(3)}";
    }

    public void Refresh()
    {
        ShowDevice();
        Autostart.IsChecked = App.StartsWithWindows;
        Tray.IsChecked = _engine.Document.Options.CloseToTray;
        FilePath.Text = _engine.File;
    }

    private void ShowDevice()
    {
        var status = _engine.Keyboard.Status;
        Device.Text = status.Link switch
        {
            LinkState.Connected => $"{status.Info!.Name}, прошивка {status.Info.Firmware}, подключена кабелем",
            LinkState.Wireless => "Виден только радиоприёмник. Печатать можно, а настраивать нужно по кабелю.",
            LinkState.OtherFirmware => "На клавиатуре другая прошивка. rubidum работает с AULA F75 Lite.",
            LinkState.Failed => status.Problem,
            _ => "Не подключена",
        };
        Rewrite.IsEnabled = status.Link == LinkState.Connected;
    }

    private async void OnRewrite(object sender, RoutedEventArgs e)
    {
        _engine.Keyboard.WriteAgain();
        for (var i = 0; i < 40 && !_engine.Keyboard.Settled; i++)
        {
            await Task.Delay(50);
        }
        _window.Say(_engine.Keyboard.Settled ? "Настройки записаны в клавиатуру." : "Клавиатура не ответила. Проверьте кабель и попробуйте ещё раз.");
    }

    private void OnAutostart(object sender, RoutedEventArgs e)
    {
        App.StartsWithWindows = Autostart.IsChecked == true;
        Autostart.IsChecked = App.StartsWithWindows;
    }

    private void OnTray(object sender, RoutedEventArgs e)
    {
        _engine.Document.Options.CloseToTray = Tray.IsChecked == true;
        _engine.Commit();
    }

    private void OnExport(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = Kind, FileName = $"rubidum {DateTime.Now:yyyy-MM-dd}.json" };
        if (dialog.ShowDialog(_window) == true)
        {
            Try(() =>
            {
                File.WriteAllText(dialog.FileName, _engine.Snapshot());
                _window.Say($"Копия сохранена: {dialog.FileName}");
            });
        }
    }

    private void OnImport(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = Kind };
        if (dialog.ShowDialog(_window) == true)
        {
            Try(() =>
            {
                var document = Store.Parse(File.ReadAllText(dialog.FileName));
                var before = _engine.Snapshot();
                _engine.Replace(document);
                _window.Say("Настройки загружены из копии.", () => _engine.Replace(Store.Parse(before)));
            });
        }
    }

    private void OnFolder(object sender, RoutedEventArgs e) =>
        Try(() => Process.Start(new ProcessStartInfo(Path.GetDirectoryName(_engine.File)!) { UseShellExecute = true })?.Dispose());

    private void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            _window.Say($"Не получилось: {e.Message}");
        }
    }
}

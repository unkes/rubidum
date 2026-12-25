using System.IO;
using System.Windows;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Rubidum.Ui;

public sealed partial class App : Application
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private EventWaitHandle? _show, _quit;
    private Engine? _engine;
    private MainWindow? _window;
    private Forms.NotifyIcon? _tray;
    private bool _closing;

    /// <summary>Whether Windows starts rubidum when the user signs in. Kept in Windows, not in our file.</summary>
    internal static bool StartsWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue("rubidum") is string;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value)
            {
                key.SetValue("rubidum", $"\"{Environment.ProcessPath}\" --tray");
            }
            else
            {
                key.DeleteValue("rubidum", throwOnMissingValue: false);
            }
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var data = Array.IndexOf(e.Args, "--data") is var i and >= 0 && i + 1 < e.Args.Length ? Path.GetFullPath(e.Args[i + 1]) : Store.DefaultFolder;
        var name = $"rubidum-{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(data.ToUpperInvariant())))[..16]}";
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, name, out var first);
        _quit = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-quit");
        var quit = e.Args.Contains("--quit");
        if (!first || quit)
        {
            if (!first)
            {
                (quit ? _quit : _show).Set(); // already running: that one opens its window or ends
            }
            Shutdown();
            return;
        }
        ThreadPool.RegisterWaitForSingleObject(_quit, (_, _) => Dispatcher.BeginInvoke(Quit), null, Timeout.Infinite, executeOnlyOnce: true);
        ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => Dispatcher.BeginInvoke(Open), null, Timeout.Infinite, executeOnlyOnce: false);
        DispatcherUnhandledException += (_, x) =>
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "rubidum-errors.log"), $"{DateTime.Now:s} {x.Exception}\n\n");
            _window?.Say($"Внутренняя ошибка: {x.Exception.Message}");
            x.Handled = true;
        };

        _engine = new Engine(new Store(data), Drivers.All[0], new WindowsInput(), a => Dispatcher.BeginInvoke(a));
        BuildTray();
        SessionEnding += (_, _) => _engine.Flush();
        if (!e.Args.Contains("--tray"))
        {
            Open();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        if (_engine is { } engine)
        {
            Task.Run(async () => await engine.DisposeAsync()).Wait(3000);
        }
        base.OnExit(e);
    }

    private void Open()
    {
        if (_window is null)
        {
            _window = new MainWindow(_engine!);
            _window.Closing += (_, e) =>
            {
                if (_closing || !_engine!.Document.Options.CloseToTray)
                {
                    Dispatcher.BeginInvoke((Action)Shutdown);
                    return;
                }
                e.Cancel = true;
                _window.Hide();
                if (!_engine.Document.Options.TrayExplained)
                {
                    _engine.Document.Options.TrayExplained = true;
                    _engine.Commit();
                    _tray!.ShowBalloonTip(8000, "rubidum работает дальше", "Значок у часов открывает окно. Выйти совсем: правая кнопка по значку.", Forms.ToolTipIcon.None);
                }
            };
        }
        _window.Show();
        if (_window.WindowState == WindowState.Minimized)
        {
            _window.WindowState = WindowState.Normal;
        }
        _window.Activate();
    }

    private void Quit()
    {
        _closing = true;
        Shutdown();
    }

    private void BuildTray()
    {
        var menu = new Forms.ContextMenuStrip { Renderer = new Forms.ToolStripProfessionalRenderer(new TrayColors()), ShowImageMargin = false };
        menu.Opening += (_, _) =>
        {
            menu.Items.Clear();
            menu.Items.Add(Item("Открыть rubidum", false, Open));
            menu.Items.Add(new Forms.ToolStripSeparator());
            foreach (var profile in _engine!.Data.Profiles)
            {
                menu.Items.Add(Item($"Профиль «{profile.Name}»", profile == _engine.Data.ActiveProfile, () => _engine.Select(profile.Id)));
            }
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(Item("Выйти", false, Quit));
        };
        menu.Items.Add("-"); // an empty menu would not open at all
        using var icon = GetResourceStream(new Uri("rubidum.ico", UriKind.Relative))!.Stream;
        _tray = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(icon, Forms.SystemInformation.SmallIconSize),
            Text = "rubidum",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                Open();
            }
        };
    }

    private static Forms.ToolStripMenuItem Item(string text, bool active, Action click)
    {
        var item = new Forms.ToolStripMenuItem(active ? $"{text}  ✓" : text) { ForeColor = System.Drawing.Color.FromArgb(0xED, 0xE7, 0xE4), Padding = new Forms.Padding(4, 3, 4, 3) };
        item.Click += (_, _) => click();
        return item;
    }

    private sealed class TrayColors : Forms.ProfessionalColorTable
    {
        private static readonly System.Drawing.Color Back = System.Drawing.Color.FromArgb(0x1E, 0x1B, 0x1C), Line = System.Drawing.Color.FromArgb(0x3A, 0x34, 0x36);

        public override System.Drawing.Color ToolStripDropDownBackground => Back;

        public override System.Drawing.Color MenuBorder => Line;

        public override System.Drawing.Color MenuItemBorder => Line;

        public override System.Drawing.Color MenuItemSelected => Line;

        public override System.Drawing.Color SeparatorDark => Line;

        public override System.Drawing.Color SeparatorLight => Back;
    }
}

using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Rubidum.Ui;

namespace Rubidum.Tests;

/// <summary>Uses the window without ever showing it, on a made-up keyboard, and leaves pictures of every page.</summary>
internal static class WindowTests
{
    private static string _folder = "";

    public static int Run(string folder)
    {
        _folder = Directory.CreateDirectory(folder).FullName;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                Use();
            }
            catch (Exception e)
            {
                failure = e;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Console.WriteLine(failure is null ? "window ok" : $"FAIL {failure}");
        return failure is null ? 0 : 1;
    }

    private static void Use()
    {
        // Not App itself: it would start the real program, with the real keyboard and settings.
        _ = new Application
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown,
            Resources = new ResourceDictionary { Source = new Uri("pack://application:,,,/rubidum;component/Theme.xaml") },
        };
        var dispatcher = Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        var data = Directory.CreateTempSubdirectory("rubidum").FullName;
        var f75 = new FakeF75();
        var driver = new AulaF75LiteDriver();
        var service = new KeyboardService(driver, () => [FakeF75.Device], _ => f75);
        var engine = new Engine(new Store(data), driver, new FakeInput(), a => dispatcher.BeginInvoke(a), service, desktop: false);
        var window = new MainWindow(engine);
        var root = (FrameworkElement)window.Content;
        Wait(() => engine.Keyboard.Settled);
        Wait(() => Text(root).Contains("по кабелю"));

        // keys
        var keys = (KeysPage)window.Go("Клавиши");
        Picture(root, "keys-empty");
        keys.Select("3,1");
        Click(Find<RadioButton>(keys, b => b.Content is "B"));
        Wait(() => f75.Keymap[0][9] == 0x05);
        Picture(root, "keys-key");
        Click(Find<Button>(keys, b => b.Content is "Вернуть стандартное"));
        Wait(() => f75.Keymap[0][9] == 0x04);

        keys.Select("0,2");
        Kind(keys, "Медиа и система");
        Click(Find<RadioButton>(keys, b => b.Content is "Пуск / пауза"));
        Wait(() => f75.Keymap[0][12] == 0xAE);
        Picture(root, "keys-media");
        keys.Select("0,3");
        Kind(keys, "Сочетание клавиш");
        Click(Find<Button>(keys, b => b.Content is "Снимок области"));
        Wait(() => f75.Keymap[0][18] == 0x68);
        Picture(root, "keys-shortcut");
        keys.Select("0,4");
        Kind(keys, "Набрать текст");
        Find<TextBox>(keys, b => b.Name == "TextValue").Text = "Всем привет!";
        Click(Find<Button>(Find<DockPanel>(keys, p => p.Name == "TextEditor"), b => b.Content is "Назначить"));
        Wait(() => f75.Keymap[0][24] == 0x69);
        Picture(root, "keys-text");
        keys.Select("0,5");
        Kind(keys, "Открыть программу");
        Find<TextBox>(keys, b => b.Name == "LaunchTarget").Text = @"C:\Program Files\Mozilla Firefox\firefox.exe";
        Click(Find<Button>(Find<DockPanel>(keys, p => p.Name == "LaunchEditor"), b => b.Content is "Назначить"));
        Wait(() => f75.Keymap[0][30] == 0x6A);
        Wait(() => Find<WrapPanel>(keys, p => p.Name == "AppChips").Children.Count > 0);
        Picture(root, "keys-launch");
        keys.Select("3,0");
        Kind(keys, "Отключить");
        Click(Find<Button>(keys, b => b.Content is "Отключить клавишу"));
        Wait(() => f75.Keymap[0][3] == 0);
        Picture(root, "keys-off");

        // a macro, made from the key
        keys.Select("0,6");
        Kind(keys, "Макрос");
        Click(Find<Button>(keys, b => b.Content is "Создать макрос"));
        var macros = (MacrosPage)window.Go("Макросы");
        Find<TextBox>(macros, b => b.Name == "NameBox").Text = "Быстрая закупка";
        engine.Document.Macros[0].Steps.AddRange([new KeyStep(0x05), new DelayStep(80), new KeyStep(0xE1, Stroke.Down), new KeyStep(0x21, Stroke.Tap, 30), new KeyStep(0xE1, Stroke.Up), new MouseStep(MouseButton.Left)]);
        Click(Find<Button>(macros, b => b.Content is "Текст"));
        Check(engine.Document.Macros[0].Steps.Count == 7, "a step was added");
        macros.Refresh();
        Picture(root, "macros");
        Check(Text(root).Contains("Назначен на: F5"), "where it is used");
        Click(Find<Button>(macros, b => b.Content is "Удалить"));
        Check(engine.Document.Macros.Count == 0 && engine.Data.ActiveProfile.Find(0, "0,6") is null, "deleted together with its use");
        Picture(root, "macros-empty");
        Click(Find<Button>(root, b => b.Content is "Вернуть"));
        Check(engine.Document.Macros.Count == 1 && engine.Data.ActiveProfile.Find(0, "0,6") is not null, "and brought back");

        window.Go("Клавиши");
        keys.SelectLayer(1);
        keys.Select("3,2");
        Kind(keys, "Функция клавиатуры");
        Picture(root, "keys-fn");
        keys.SelectLayer(0);
        keys.Select(KeyboardModel.KnobRight);
        Picture(root, "keys-knob");
        keys.Select("0,6");
        Picture(root, "keys-macro");

        // game
        var game = (GamePage)window.Go("Игра");
        var socd = Find<CheckBox>(game, b => b.Name == "Socd");
        socd.IsChecked = true;
        Click(socd);
        Find<Slider>(game, s => s.Name == "Release").Value = 5;
        Wait(() => f75.Config is [5, 20, 1, 1, 0, ..]);
        Wait(() => engine.Keyboard.Settled);
        f75.Config[3] = 0; // Fn+S on the keyboard
        engine.LookAtKeyboardAsync().Wait();
        Wait(() => socd.IsChecked == false);
        Picture(root, "game");

        // profiles
        var profiles = (ProfilesPage)window.Go("Профили");
        Click(Find<Button>(profiles, b => b.Content is "Создать профиль"));
        Find<TextBox>(profiles, b => b.Name == "NameBox").Text = "CS2";
        engine.Data.ActiveProfile.Programs.Add("cs2.exe");
        engine.Commit();
        profiles.Refresh();
        Check(engine.Data.Profiles.Count == 2 && engine.Data.ActiveProfile.Name == "CS2", "new profile");
        Wait(() => f75.Keymap[0][3] == 0x39);
        Picture(root, "profiles");

        window.Go("Настройки");
        Picture(root, "settings");
        window.Go("Клавиши");
        keys.Select("0,3");
        Picture(root, "small", 964, 701);

        // the list of keys that opens from a key box
        var chips = new KeyChips { Width = 460, Height = 280 };
        chips.Select(0x07);
        Picture(new Border { Background = (Brush)Application.Current.FindResource("Panel"), Child = chips, Padding = new Thickness(16) }, "picker", 492, 312);

        // really open it, but behind everything else and without taking the focus
        root.ClearValue(FrameworkElement.WidthProperty);
        root.ClearValue(FrameworkElement.HeightProperty);
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = window.Top = 40;
        window.SourceInitialized += (_, _) => SetWindowPos(new System.Windows.Interop.WindowInteropHelper(window).Handle, 1, 0, 0, 0, 0, 0x13);
        window.Show();
        foreach (var page in (string[])["Макросы", "Игра", "Профили", "Настройки", "Клавиши"])
        {
            window.Go(page);
            Pump(50);
        }
        f75.Down[1] = 1 << 3;
        Pump(300);
        Check(!keys.IsHeldShown("3,1"), "held keys are only looked at while the window is in use");
        Snap(window, "window");

        // keys pressed in the window, sent to it as messages
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        void Press(byte code, bool down)
        {
            var k = Keys.Find(code)!;
            PostMessage(handle, down ? 0x100u : 0x101u, 0, (nint)(k.Scan << 16 | (k.Extended ? 1 << 24 : 0) | 1));
            Pump(15);
        }

        keys.Select("0,7");
        Kind(keys, "Сочетание клавиш");
        Click(Find<Button>(keys, b => b.Content is "Записать"));
        Press(0xE0, true);
        Press(0xE5, true); // the right Shift counts as Shift
        Press(0x11, true);
        Press(0x11, false);
        Press(0xE5, false);
        Click(Find<Button>(Find<ScrollViewer>(keys, p => p.Name == "ShortcutEditor"), b => b.Content is "Назначить"));
        Check(engine.Data.ActiveProfile.Find(0, "0,7")!.Action.Equals(new ShortcutAction([0xE0, 0xE1, 0x11])), "recorded shortcut");

        window.Go("Макросы");
        Click(Find<Button>(macros, b => b.Content is "Создать макрос"));
        Click(Find<Button>(macros, b => b.Content is "Записать с клавиатуры"));
        foreach (var (code, down) in new (byte, bool)[] { (0xE1, true), (0x0B, true), (0x0B, false), (0xE1, false), (0x0C, true), (0x0C, false) })
        {
            Press(code, down);
        }
        Click(Find<Button>(macros, b => b.Content is string s && s.StartsWith("Остановить")));
        var strokes = string.Join(" ", engine.Document.Macros[^1].Steps.OfType<KeyStep>().Select(k => $"{k.Stroke}{Keys.LabelOf(k.Code)}"));
        Check(strokes == "DownShift TapH UpShift TapI", $"recorded macro: {strokes}");
        Pump(50);
        Snap(window, "window-macro");

        window.Go("Игра");
        var box = Find<KeyBox>(game, b => b.Content is "не задана");
        Click(box);
        Pump(100);
        Press(0x14, true);
        Press(0x14, false);
        Check(box.Code == 0x14 && engine.Data.ActiveProfile.Game.SocdPairs[2].First == 0x14, "a key picked by pressing it");
        window.Hide();
        window.Close();

        Task.Run(async () => await engine.DisposeAsync()).Wait();
        Directory.Delete(data, true);
    }

    private static void Snap(Window window, string name)
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        GetWindowRect(handle, out var r);
        var bitmap = new WriteableBitmap(r.Right - r.Left, r.Bottom - r.Top, 96, 96, PixelFormats.Bgr32, null);
        var screen = GetDC(0);
        var dc = CreateCompatibleDC(screen);
        var picture = CreateCompatibleBitmap(screen, bitmap.PixelWidth, bitmap.PixelHeight);
        SelectObject(dc, picture);
        PrintWindow(handle, dc, 2);
        var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(picture, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(source) } };
        using var file = File.Create(Path.Combine(_folder, name + ".png"));
        png.Save(file);
        ReleaseDC(0, screen);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Box
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out Box box);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(nint window, uint message, nint w, nint l);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(nint window, nint dc, uint flags);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleBitmap(nint dc, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint dc, nint what);

    private static void Kind(DependencyObject page, string name) => Click(Find<RadioButton>(page, b => b.Content is string s && s == name));

    private static void Click(ButtonBase button)
    {
        if (!button.IsEnabled)
        {
            throw new InvalidOperationException($"{button.Content} is not enabled");
        }
        if (button is RadioButton radio)
        {
            radio.IsChecked = true;
        }
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump(0);
    }

    private static void Check(bool ok, string what)
    {
        if (!ok)
        {
            throw new InvalidOperationException($"not so: {what}");
        }
    }

    private static void Wait(Func<bool> condition)
    {
        for (var i = 0; i < 300; i++)
        {
            if (condition())
            {
                return;
            }
            Pump(10);
        }
        throw new TimeoutException("waited in vain");
    }

    private static void Pump(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(ms), DispatcherPriority.ApplicationIdle, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    private static T Find<T>(DependencyObject from, Func<T, bool> which) where T : DependencyObject =>
        All(from).OfType<T>().First(which);

    private static string Text(DependencyObject from) => string.Join("\n", All(from).OfType<TextBlock>().Select(t => t.Text));

    private static IEnumerable<DependencyObject> All(DependencyObject from)
    {
        yield return from;
        foreach (var child in LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>())
        {
            foreach (var d in All(child))
            {
                yield return d;
            }
        }
    }

    private static void Picture(FrameworkElement what, string name, double width = 1184, double height = 821)
    {
        const double scale = 1.25;
        for (var i = 0; i < 2; i++)
        {
            what.Width = width;
            what.Height = height;
            what.Measure(new Size(width, height));
            what.Arrange(new Rect(0, 0, width, height));
            what.UpdateLayout();
            Pump(0);
        }
        var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(what);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
        using var file = File.Create(Path.Combine(_folder, name + ".png"));
        png.Save(file);
    }
}

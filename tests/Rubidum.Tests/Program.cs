using System.Diagnostics;
using Rubidum;
using Rubidum.Tests;

var driver = new AulaF75LiteDriver();
var model = driver.Model;
var failed = 0;

if (args.Contains("--device"))
{
    return await DeviceTests.RunAsync();
}
if (args is ["--window", var pictures])
{
    return WindowTests.Run(pictures);
}

// ------------------------------------------------------------------ keyboard model and profiles

Test("the drawing has every key once and nothing overlaps", () =>
{
    Equal(80, model.Keys.Count);
    Equal(80, model.Keys.Select(k => AulaF75LiteDriver.IndexOf(k.Id)).Distinct().Count());
    foreach (var k in model.Keys)
    {
        Equal(k.Id, AulaF75LiteDriver.KeyAt(AulaF75LiteDriver.IndexOf(k.Id)));
        True(k.X + k.Width <= model.Width && k.Y + 1 <= model.Height, k.Id);
        True(!model.Keys.Any(o => o != k && o.Y == k.Y && o.X < k.X + k.Width && k.X < o.X + o.Width), $"{k.Id} overlaps");
    }
});

Test("an untouched profile is the firmware's default", () =>
{
    var c = Compile(new Profile());
    Equal(0x04, c.Keymap[0][9]);
    Equal(0xD0, c.Keymap[0][8 * 6 + 5]);
    Equal(0xA8, c.Keymap[0][14 * 6]);
    Equal(0x01, c.Keymap[1][9]);
    Equal(0xD5, c.Keymap[1][2 * 6 + 3]);
    Equal("03 14 01 00 00 AA A9 04 07 1A 16 00 00 00 00", Hex(c.Config));
    Equal(0, c.AppKeys.Count + c.SpareKeys.Count);
});

Test("every kind of action gets its code", () =>
{
    var p = new Profile();
    p.Set(model, 0, "3,0", new KeyAction(0x29));
    p.Set(model, 0, "3,1", new DisabledAction());
    p.Set(model, 0, "3,2", new MediaAction(MediaKey.PlayPause));
    p.Set(model, 0, "3,3", new BoardAction(BoardFunction.Socd));
    p.Set(model, 1, "3,2", new SameAsBaseAction());
    p.Set(model, 0, KeyboardModel.KnobLeft, new KeyAction(0x50));
    p.Set(model, 0, KeyboardModel.KnobRight, new ShortcutAction([Keys.LeftCtrl, 0x2E]));
    var c = Compile(p);
    Equal("29 00 AE D5", $"{c.Keymap[0][3]:X2} {c.Keymap[0][9]:X2} {c.Keymap[0][15]:X2} {c.Keymap[0][21]:X2}");
    Equal(0x01, c.Keymap[1][15]);
    Equal(0x50, c.Config[5]);
    Equal(0x68, c.Config[6]);
    True(c.SpareKeys.ContainsKey(0x68), "knob action");
});

Test("each media key has a code of its own", () =>
{
    var codes = model.Media.Select(m =>
    {
        var p = new Profile();
        p.Set(model, 0, "3,1", new MediaAction(m));
        return Compile(p).Keymap[0][9];
    }).ToList();
    Equal(codes.Count, codes.Distinct().Count());
    True(codes.All(c => c is >= 0xA5 and <= 0xC2), "range");
});

Test("setting a key back to its default leaves nothing behind", () =>
{
    var p = new Profile();
    p.Set(model, 0, "3,1", new KeyAction(0x05));
    p.Set(model, 0, "3,1", new KeyAction(0x04));
    Equal(0, p.Assignments.Count);
    p.Set(model, 0, "3,1", new KeyAction(0x05));
    p.Set(model, 0, "3,1", null);
    Equal(0, p.Assignments.Count);
});

Test("eight actions work without the cable, the ninth needs it", () =>
{
    var p = new Profile();
    for (var i = 0; i < 9; i++)
    {
        p.Set(model, 0, $"1,{i}", new TextAction($"{i}"));
    }
    var c = Compile(p);
    Equal(8, p.SlotsUsed);
    Equal(8, c.SpareKeys.Count);
    Equal(0xF0, c.Keymap[0][8 * 6 + 1]);
    Equal(new TextAction("8"), c.AppKeys[8 * 6 + 1]);
    True(!p.SetWireless(model, p.Find(0, "1,8")!, true), "no code is left");
    p.Set(model, 0, "1,3", null);
    True(p.SetWireless(model, p.Find(0, "1,8")!, true), "one is free again");
    Equal(3, p.Find(0, "1,8")!.Slot);
    Equal(0x6B, Compile(p).Keymap[0][8 * 6 + 1]);
});

Test("a real F13 is not used for an action as well", () =>
{
    var p = new Profile();
    p.Set(model, 0, "1,1", new TextAction("a"));
    Equal(0, p.Find(0, "1,1")!.Slot);
    p.Set(model, 0, "1,2", new KeyAction(0x68));
    Equal(1, p.Find(0, "1,1")!.Slot);
});

Test("the same key with and without Fn can be told apart", () =>
{
    var p = new Profile();
    p.Set(model, 0, "3,1", new TextAction("plain"));
    p.Set(model, 1, "3,1", new TextAction("fn"));
    p.SetWireless(model, p.Find(0, "3,1")!, false);
    p.SetWireless(model, p.Find(1, "3,1")!, false);
    var c = Compile(p);
    Equal(0, c.Conflicts.Count);
    Equal(1, c.AppKeys.Count);
    Equal(1, c.SpareKeys.Count);
});

Test("timing is kept within what the firmware takes", () =>
{
    var c = Compile(new Profile { Game = { ReleaseMs = 0, LockMs = 5000, SocdMode = SocdMode.Neutral, Socd = true } });
    Equal("01 64 02 01", Hex(c.Config[..4]));
});

// ------------------------------------------------------------------ file

Test("everything survives saving and loading", () => InFolder(folder =>
{
    var store = new Store(folder);
    var doc = store.Load();
    var macro = new Macro { Name = "Тест «1»", Mode = MacroMode.Repeat, Times = 3, Steps = [new KeyStep(4), new DelayStep(5), new TextStep("Привет"), new MouseStep(MouseButton.Back, Stroke.Down), new WheelStep(-2)] };
    doc.Macros.Add(macro);
    var p = doc.For(model).Profiles[0];
    p.Programs.Add("cs2.exe");
    foreach (var (key, action) in new (string, KeyFunction)[]
    {
        ("1,1", new KeyAction(5)), ("1,2", new MediaAction(MediaKey.Mute)), ("1,3", new BoardAction(BoardFunction.WinLock)), ("1,4", new DisabledAction()),
        ("1,5", new ShortcutAction([0xE0, 6])), ("1,6", new MacroAction(macro.Id)), ("1,7", new LaunchAction(@"C:\a b.exe", "-x")), ("1,8", new TextAction("ё\n")), ("1,9", new ProfileAction(p.Id)),
    })
    {
        p.Set(model, 0, key, action);
    }
    doc.For(model).Written[0x68] = new TextAction("w");
    store.Save(doc);
    var again = store.Load();
    var q = again.For(model).Profiles[0];
    Equal(9, q.Assignments.Count);
    True(p.Assignments.Zip(q.Assignments).All(z => z.First.Action.Equals(z.Second.Action) && z.First.Slot == z.Second.Slot), "actions");
    True(macro.Steps.SequenceEqual(again.Macros[0].Steps), "steps");
    Equal("Тест «1»", again.Macros[0].Name);
    Equal(new TextAction("w"), again.For(model).Written[0x68]);
    True(File.ReadAllText(store.File).Contains("Привет"), "readable");
}));

Test("a broken file is put aside, not lost", () => InFolder(folder =>
{
    File.WriteAllText(Path.Combine(folder, "rubidum.json"), "{ nonsense");
    var store = new Store(folder);
    Equal(0, store.Load().Macros.Count);
    True(store.Problem is not null, "says so");
    Equal("{ nonsense", File.ReadAllText(Directory.GetFiles(folder, "rubidum.broken-*").Single()));
}));

Test("a file from a newer version is not overwritten", () => InFolder(folder =>
{
    File.WriteAllText(Path.Combine(folder, "rubidum.json"), "{ \"version\": 2 }");
    new Store(folder).Load();
    Equal(1, Directory.GetFiles(folder, "rubidum.broken-*").Length);
}));

// ------------------------------------------------------------------ keyboard

await TestAsync("only what differs is written", async () =>
{
    var f75 = new FakeF75();
    await using var c = await driver.ConnectAsync(f75, default);
    await c.WriteAsync(Compile(new Profile()), default);
    Equal(0, f75.KeymapWrites + f75.ConfigWrites);
    var p = new Profile();
    p.Set(model, 0, "3,1", new KeyAction(0x05));
    await c.WriteAsync(Compile(p), default);
    Equal(1, f75.KeymapWrites);
    Equal(0x05, f75.Keymap[0][9]);
    Equal(0, f75.ConfigWrites);
});

await TestAsync("lost packets are sent again", async () =>
{
    var f75 = new FakeF75();
    await using var c = await driver.ConnectAsync(f75, default);
    f75.IgnoreNext = 2;
    True(!(await c.ReadStateAsync(default)).Socd, "answer");
    f75.IgnoreNext = 3;
    await Throws<TimeoutException>(() => c.ReadStateAsync(default));
});

await TestAsync("SOCD switched on the keyboard stays that way", async () =>
{
    var f75 = new FakeF75();
    await using var c = await driver.ConnectAsync(f75, default);
    var p = new Profile();
    await c.WriteAsync(Compile(p), default);
    f75.Config[3] = 1; // Fn+S
    p.Game.ReleaseMs = 2;
    True((await c.WriteAsync(Compile(p), default)).Socd, "kept");
    Equal(1, f75.Config[3]);
    Equal(5, f75.Config[0]);
    p.Game.Socd = true;
    await c.WriteAsync(Compile(p), default);
    p.Game.Socd = false;
    await c.WriteAsync(Compile(p), default);
    Equal(0, f75.Config[3]);
});

await TestAsync("keys held are named", async () =>
{
    var f75 = new FakeF75();
    await using var c = await driver.ConnectAsync(f75, default);
    f75.Down[1] = 1 << 3;
    f75.Down[14] = 1;
    Equal("3,1 knob", string.Join(" ", await c.ReadKeysAsync(default)));
});

Test("devices are told apart", () =>
{
    Equal(MatchResult.Yes, driver.Match(FakeF75.Device));
    Equal(MatchResult.No, driver.Match(FakeF75.Device with { UsagePage = 1, Usage = 6 }));
    Equal(MatchResult.OtherFirmware, driver.Match(FakeF75.Device with { Product = "AULA F75" }));
    Equal(MatchResult.Receiver, driver.Match(FakeF75.Device with { VendorId = 0x3554, ProductId = 0xFA09 }));
});

// ------------------------------------------------------------------ macros

await TestAsync("a macro plays its steps with the right pauses", async () =>
{
    var input = new FakeInput();
    var player = new MacroPlayer(input);
    player.Press(new Macro { Steps = [new KeyStep(0xE1, Stroke.Down), new KeyStep(4, Stroke.Tap, 30), new KeyStep(0xE1, Stroke.Up), new DelayStep(50), new MouseStep(MouseButton.Left, Stroke.Tap, 10), new WheelStep(1), new TextStep("hi")] });
    await Until(() => player.Running.Count == 0);
    Equal("+Shift +A -A -Shift +Left -Left wheel1 \"hi\"", input.Log);
    var t = input.Times;
    Near(30, t[2] - t[1], 4);
    Near(50, t[4] - t[3], 4);
    Near(10, t[5] - t[4], 4);
});

await TestAsync("a long macro does not drift", async () =>
{
    var input = new FakeInput();
    var player = new MacroPlayer(input);
    player.Press(new Macro { Mode = MacroMode.Repeat, Times = 100, Pause = 5, Steps = [new KeyStep(4, Stroke.Tap, 5)] });
    await Until(() => player.Running.Count == 0);
    Equal(200, input.Times.Length);
    Near(995, input.Times[^1] - input.Times[0], 25);
});

await TestAsync("hold: plays while the key is down and lets go of everything", async () =>
{
    var input = new FakeInput();
    var player = new MacroPlayer(input);
    var macro = new Macro { Mode = MacroMode.WhileHeld, Pause = 1, Steps = [new KeyStep(0xE0, Stroke.Down), new MouseStep(MouseButton.Right, Stroke.Down), new DelayStep(10000)] };
    player.Press(macro);
    await Until(() => input.Times.Length == 2);
    player.Release(macro.Id);
    await Until(() => player.Running.Count == 0);
    Equal("+Ctrl +Right -Ctrl -Right", input.Log);
});

await TestAsync("toggle: the second press ends it, letting go does not", async () =>
{
    var input = new FakeInput();
    var player = new MacroPlayer(input);
    var macro = new Macro { Mode = MacroMode.Toggle, Pause = 2, Steps = [new KeyStep(4, Stroke.Tap, 2)] };
    player.Press(macro);
    player.Release(macro.Id);
    await Until(() => input.Count("+A") > 5);
    player.Press(macro);
    await Until(() => player.Running.Count == 0);
    Equal(input.Count("+A"), input.Count("-A"));
});

await TestAsync("a macro cannot start itself", async () =>
{
    var input = new FakeInput();
    var player = new MacroPlayer(input);
    player.Press(new Macro { Steps = [new KeyStep(0x68), new KeyStep(4)] });
    await Until(() => player.Running.Count == 0);
    Equal("+A -A", input.Log);
});

Test("recording: taps stay taps, overlapping keys keep their order", () =>
{
    var r = new MacroRecorder(pauses: true);
    r.Add(9, false, 0); // was down before
    foreach (var (code, down, ms) in new (byte, bool, double)[] { (4, true, 100), (4, true, 130), (4, false, 150), (0xE1, true, 250), (5, true, 260), (0xE1, false, 280), (5, false, 281), (6, true, 300) })
    {
        r.Add(code, down, ms);
    }
    Equal("KeyStep4Tap50 Delay100 KeyStep225Down20 Delay10 KeyStep5Down20 Delay20 KeyStep225Up20 Delay1 KeyStep5Up20 Delay19 KeyStep6Down20 KeyStep6Up20",
        string.Join(" ", r.Finish().Select(x => x is KeyStep k ? $"KeyStep{k.Code}{k.Stroke}{k.Hold}" : $"Delay{((DelayStep)x).Ms}")));
    var plain = new MacroRecorder(pauses: false);
    plain.Add(4, true, 0);
    plain.Add(4, false, 500);
    Equal(new KeyStep(4), plain.Finish().Single());
});

Test("half a SOCD pair is not sent", () =>
{
    var c = Compile(new Profile { Game = { SocdPairs = [new(4, 0), new(0x1A, 0x16)] } });
    Equal("00 00 1A 16 00 00 00 00", Hex(c.Config[7..]));
});

// ------------------------------------------------------------------ all together

await TestAsync("a key on the keyboard does what it was set to", () => WithEngine(async (engine, f75, input, _) =>
{
    var p = engine.Current;
    p.Set(model, 0, "3,1", new ShortcutAction([Keys.LeftCtrl, Keys.LeftShift, 0x29]));
    p.SetWireless(model, p.Find(0, "3,1")!, false);
    engine.Commit();
    await Until(() => f75().Keymap[0][9] == 0xF0 && engine.Keyboard.Settled);
    f75().Press(9, true);
    Equal("+Ctrl +Shift +Esc", input.Log);
    f75().Press(9, false);
    Equal("+Ctrl +Shift +Esc -Esc -Shift -Ctrl", input.Log);
}));

await TestAsync("pulling the cable lets go of a held shortcut; plugging in writes the profile again", () => WithEngine(async (engine, f75, input, replug) =>
{
    var p = engine.Current;
    p.Set(model, 0, "3,1", new ShortcutAction([Keys.LeftCtrl, 6]));
    p.SetWireless(model, p.Find(0, "3,1")!, false);
    engine.Commit();
    await Until(() => f75().Keymap[0][9] == 0xF0 && engine.Keyboard.Settled);
    f75().Press(9, true);
    var old = f75();
    replug();
    old.Unplug();
    await Until(() => input.Log == "+Ctrl +C -C -Ctrl");
    await Until(() => f75().Keymap[0][9] == 0xF0 && engine.Keyboard.Settled);
    Equal(LinkState.Connected, engine.Keyboard.Status.Link);
}));

await TestAsync("a profile switches on with its program and off again", () => WithEngine(async (engine, f75, _, _) =>
{
    var game = new Profile { Name = "Игра", Programs = ["CS2.exe"], Game = { WinLock = true } };
    game.Set(model, 0, "3,0", new KeyAction(0xE0));
    engine.Data.Profiles.Add(game);
    engine.Commit();
    engine.OnProgram("cs2.exe");
    Equal(game.Id, engine.Current.Id);
    await Until(() => f75().Keymap[0][3] == 0xE0 && f75().Config[4] == 1 && engine.Keyboard.Settled);
    engine.OnProgram("explorer.exe");
    await Until(() => f75().Keymap[0][3] == 0x39 && f75().Config[4] == 0);
    engine.Document.Options.SwitchProfiles = false;
    engine.OnProgram("cs2.exe");
    True(engine.Current.Id != game.Id, "switched off in the options");
}));

await TestAsync("Fn+S on the keyboard shows up in the profile", () => WithEngine(async (engine, f75, _, _) =>
{
    await Until(() => engine.Keyboard.Settled);
    f75().Config[3] = 1;
    await engine.LookAtKeyboardAsync();
    True(engine.Current.Game.Socd, "adopted");
}));

await TestAsync("a key can start a program and switch the profile", () => WithEngine(async (engine, f75, _, _) =>
{
    var other = new Profile { Name = "Другой" };
    engine.Data.Profiles.Add(other);
    engine.Current.Set(model, 0, "3,1", new LaunchAction("notepad", "x.txt"));
    engine.Current.Set(model, 0, "3,2", new ProfileAction(other.Id));
    foreach (var a in engine.Current.Assignments)
    {
        a.Slot = null;
    }
    engine.Commit();
    await Until(() => f75().Keymap[0][15] == 0xF0 && engine.Keyboard.Settled);
    f75().Press(9, true);
    await Until(() => Launched.Text == "notepad x.txt");
    f75().Press(15, true);
    await Until(() => engine.Current.Id == other.Id);
    await Until(() => f75().Keymap[0][9] == 0x04);
}));

await TestAsync("settings are on disk after closing", async () =>
{
    var folder = Directory.CreateTempSubdirectory("rubidum").FullName;
    try
    {
        await WithEngine((engine, _, _, _) =>
        {
            engine.Current.Set(model, 0, "3,1", new TextAction("x"));
            engine.Commit();
            return Task.CompletedTask;
        }, folder);
        Equal(1, new Store(folder).Load().For(model).Profiles[0].Assignments.Count);
    }
    finally
    {
        Directory.Delete(folder, true);
    }
});

// ------------------------------------------------------------------ Windows itself

Test("every key can be found by its scan code", () =>
{
    foreach (var k in Keys.All.Where(k => k.Code != 0x32))
    {
        Equal(k, Keys.FromScan(k.Scan, k.Extended));
    }
    Equal(Keys.Find(0x46), Keys.FromScan(0x54, false));
});

await TestAsync("a spare key reaches this program, press and release", async () =>
{
    using var desktop = new DesktopListener();
    var log = new List<string>();
    desktop.Key += (code, down) => { lock (log) { log.Add($"{(down ? "+" : "-")}{Keys.LabelOf(code)}"); } };
    desktop.Listen([0x6F]);
    await Task.Delay(50);
    var input = new WindowsInput();
    input.Key(0x6F, true);
    await Task.Delay(60);
    input.Key(0x6F, false);
    await Until(() => { lock (log) { return log.Count == 2; } });
    Equal("+F20 -F20", string.Join(" ", log));
});

Console.WriteLine(failed == 0 ? "all passed" : $"{failed} FAILED");
return failed;

// ------------------------------------------------------------------ helpers

AulaF75Profile Compile(Profile p) => (AulaF75Profile)driver.Compile(p);

static string Hex(byte[] bytes) => string.Join(" ", bytes.Select(b => b.ToString("X2")));

async Task WithEngine(Func<Engine, Func<FakeF75>, FakeInput, Action, Task> body, string? folder = null)
{
    var own = folder ?? Directory.CreateTempSubdirectory("rubidum").FullName;
    var f75 = new FakeF75();
    var input = new FakeInput();
    var gate = new Lock();
    var service = new KeyboardService(driver, () => [FakeF75.Device], _ => f75);
    var engine = new Engine(new Store(own), driver, input, a => { lock (gate) { a(); } }, service, desktop: false, launch: (t, a) => Launched.Text = $"{t} {a}");
    try
    {
        await Until(() => engine.Keyboard.Status.Link == LinkState.Connected);
        await body(engine, () => f75, input, () => f75 = new FakeF75());
    }
    finally
    {
        await engine.DisposeAsync();
        if (folder is null)
        {
            Directory.Delete(own, true);
        }
    }
}

static void InFolder(Action<string> body)
{
    var folder = Directory.CreateTempSubdirectory("rubidum").FullName;
    try
    {
        body(folder);
    }
    finally
    {
        Directory.Delete(folder, true);
    }
}

void Test(string name, Action body) => TestAsync(name, () =>
{
    body();
    return Task.CompletedTask;
}).GetAwaiter().GetResult();

async Task TestAsync(string name, Func<Task> body)
{
    try
    {
        await body();
        Console.WriteLine($"ok   {name}");
    }
    catch (Exception e)
    {
        failed++;
        Console.WriteLine($"FAIL {name}: {e.Message}\n{(e is CheckException ? "" : e.StackTrace)}");
    }
}

static async Task Until(Func<bool> condition)
{
    var start = Stopwatch.GetTimestamp();
    while (!condition())
    {
        if (Stopwatch.GetElapsedTime(start).TotalSeconds > 5)
        {
            throw new CheckException("waited in vain");
        }
        await Task.Delay(2);
    }
}

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
    {
        throw new CheckException($"expected {expected}, got {actual}");
    }
}

static void Near(double expected, double actual, double tolerance)
{
    if (Math.Abs(expected - actual) > tolerance)
    {
        throw new CheckException($"expected about {expected}, got {actual:F1}");
    }
}

static void True(bool condition, string what)
{
    if (!condition)
    {
        throw new CheckException(what);
    }
}

static async Task Throws<T>(Func<Task> body) where T : Exception
{
    try
    {
        await body();
    }
    catch (T)
    {
        return;
    }
    throw new CheckException($"no {typeof(T).Name}");
}

internal sealed class CheckException(string text) : Exception(text);

internal static class Launched
{
    public static volatile string Text = "";
}

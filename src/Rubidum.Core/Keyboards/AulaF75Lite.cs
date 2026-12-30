namespace Rubidum;

/// <summary>
/// AULA F75 with our own "lite" firmware. The protocol is described in the firmware's docs/keyboards/aula-f75-lite.md.
/// The keyboard forgets everything when its power goes, so a profile is written each time it appears.
/// </summary>
public sealed class AulaF75LiteDriver : IKeyboardDriver
{
    internal const int Rows = 6, Columns = 15, KeyCount = Rows * Columns, Layers = 2;
    internal const byte None = 0x00, Transparent = 0x01, App = 0xF0;

    private static readonly MediaKey?[] MediaCodes = // from 0xA5 on
    [
        MediaKey.PowerOff, MediaKey.Sleep, null, MediaKey.Mute, MediaKey.VolumeUp, MediaKey.VolumeDown, MediaKey.NextTrack,
        MediaKey.PreviousTrack, MediaKey.Stop, MediaKey.PlayPause, null, null, MediaKey.Mail, MediaKey.Calculator, MediaKey.Explorer,
        MediaKey.Search, MediaKey.BrowserHome, MediaKey.Back, MediaKey.Forward, null, MediaKey.Refresh, MediaKey.Favorites,
        MediaKey.FastForward, MediaKey.Rewind, MediaKey.BrightnessUp, MediaKey.BrightnessDown, null, null, MediaKey.ShowWindows, null,
    ];

    public KeyboardModel Model { get; } = BuildModel();

    public IReadOnlyList<string> DeviceIds { get; } = ["vid_258a&pid_010c", "vid_3554&pid_fa09"];

    public MatchResult Match(HidInterface d)
    {
        if (d is { VendorId: 0x3554, ProductId: 0xFA09 })
        {
            return MatchResult.Receiver;
        }
        if (d is not { VendorId: 0x258A, ProductId: 0x010C })
        {
            return MatchResult.No;
        }
        if (!d.Product.StartsWith("AULA F75 Lite", StringComparison.Ordinal))
        {
            return MatchResult.OtherFirmware;
        }
        return d is { UsagePage: 0xFF60, Usage: 0x61 } ? MatchResult.Yes : MatchResult.No;
    }

    public CompiledProfile Compile(Profile profile)
    {
        var c = new AulaF75Profile();
        for (var layer = 0; layer < Layers; layer++)
        {
            foreach (var key in Model.Keys.Append(Model.Knob!))
            {
                c.Keymap[layer][IndexOf(key.Id)] = CodeFor(profile, c, layer, key.Id, IndexOf(key.Id));
            }
        }
        var g = profile.Game;
        c.Config[0] = Ticks(g.ReleaseMs, GameSettings.MostReleaseMs);
        c.Config[1] = Ticks(g.LockMs, GameSettings.MostLockMs);
        c.Config[2] = (byte)(g.SocdMode == SocdMode.Neutral ? 2 : 1);
        c.Config[3] = (byte)(g.Socd ? 1 : 0);
        c.Config[4] = (byte)(g.WinLock ? 1 : 0);
        c.Config[5] = CodeFor(profile, c, 0, KeyboardModel.KnobLeft, KeyCount);
        c.Config[6] = CodeFor(profile, c, 0, KeyboardModel.KnobRight, KeyCount + 1);
        for (var i = 0; i < Math.Min(Model.SocdPairs, g.SocdPairs.Count); i++)
        {
            var (first, second) = g.SocdPairs[i];
            if (first != 0 && second != 0 && first != second)
            {
                c.Config[7 + 2 * i] = first;
                c.Config[8 + 2 * i] = second;
            }
        }
        return c;
    }

    public CompiledProfile CompileSwitchCheck(Profile profile)
    {
        var c = (AulaF75Profile)Compile(profile);
        c.AppKeys.Clear();
        c.SpareKeys.Clear();
        foreach (var layer in c.Keymap)
        {
            Array.Clear(layer);
            foreach (var key in Model.Keys)
            {
                layer[IndexOf(key.Id)] = App;
            }
        }
        c.Config[0] = c.Config[1] = 1;
        c.Config[5] = c.Config[6] = None;
        return c;
    }

    public string KeyOf(int number) => KeyAt(number);

    public async Task<IKeyboardConnection> ConnectAsync(IHidChannel channel, CancellationToken cancel)
    {
        var connection = new AulaF75Connection(channel, this);
        try
        {
            await connection.StartAsync(cancel).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    internal static byte Ticks(double ms, double most) => (byte)Math.Round(Math.Clamp(ms, GameSettings.StepMs, most) / GameSettings.StepMs);

    /// <summary>"row,column" to the keyboard's own number: column by column.</summary>
    internal static int IndexOf(string key)
    {
        if (key == KeyboardModel.KnobPress)
        {
            return 14 * Rows;
        }
        var comma = key.IndexOf(',');
        return int.Parse(key.AsSpan(comma + 1)) * Rows + int.Parse(key.AsSpan(0, comma));
    }

    internal static string KeyAt(int index) =>
        index == 14 * Rows ? KeyboardModel.KnobPress : $"{index % Rows},{index / Rows}";

    private byte CodeFor(Profile profile, AulaF75Profile c, int layer, string key, int index)
    {
        var assignment = profile.Find(layer, key);
        var action = assignment?.Action ?? Model.DefaultFor(layer, key);
        switch (action)
        {
            case KeyAction k:
                return k.Code;
            case MediaAction m:
                var at = Array.IndexOf(MediaCodes, m.Key);
                return at < 0 ? None : (byte)(0xA5 + at);
            case BoardAction b:
                return b.Function switch
                {
                    BoardFunction.Fn => 0xD0,
                    BoardFunction.Pair => 0xD1,
                    BoardFunction.Bluetooth1 => 0xD2,
                    BoardFunction.Bluetooth2 => 0xD3,
                    BoardFunction.Bluetooth3 => 0xD4,
                    BoardFunction.Socd => 0xD5,
                    BoardFunction.WinLock => 0xD6,
                    BoardFunction.Defaults => 0xD7,
                    _ => None,
                };
            case SameAsBaseAction:
                return layer == 0 ? None : Transparent;
            case HostAction host:
                if (assignment!.Slot is { } slot)
                {
                    c.SpareKeys[Model.SpareCodes[slot]] = host;
                    return Model.SpareCodes[slot];
                }
                if (!c.AppKeys.TryAdd(index, host)) // the keyboard does not say which layer it was
                {
                    c.Conflicts.Add((layer, key));
                    return None;
                }
                return App;
            default:
                return None;
        }
    }

    private static KeyboardModel BuildModel()
    {
        var keys = new List<PhysicalKey>();
        void Row(int row, double y, params (int Column, double X, double Width)[] list) =>
            keys.AddRange(list.Select(k => new PhysicalKey($"{row},{k.Column}", k.X, y, k.Width)));
        static IEnumerable<(int, double, double)> Run(int column, double x, int count) =>
            Enumerable.Range(0, count).Select(i => (column + i, x + i, 1.0));

        Row(0, 0, [(0, 0, 1), .. Run(2, 1.25, 4), .. Run(6, 5.5, 4), .. Run(10, 9.75, 4)]);
        Row(1, 1.25, [.. Run(0, 0, 13), (13, 13, 2), (14, 15, 1)]);
        Row(2, 2.25, [(0, 0, 1.5), .. Run(1, 1.5, 12), (13, 13.5, 1.5), (14, 15, 1)]);
        Row(3, 3.25, [(0, 0, 1.75), .. Run(1, 1.75, 11), (13, 12.75, 2.25), (14, 15, 1)]);
        Row(4, 4.25, [(0, 0, 2.25), .. Run(1, 2.25, 10), (11, 12.25, 1.75), (13, 14, 1), (14, 15, 1)]);
        Row(5, 5.25, [(0, 0, 1.25), (1, 1.25, 1.25), (2, 2.5, 1.25), (5, 3.75, 6.25), (8, 10, 1), (9, 11, 1), .. Run(12, 13, 3)]);

        byte[][] codes =
        [
            [0x29, 0, 0x3A, 0x3B, 0x3C, 0x3D, 0x3E, 0x3F, 0x40, 0x41, 0x42, 0x43, 0x44, 0x45, 0],
            [0x35, 0x1E, 0x1F, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x2D, 0x2E, 0x2A, 0x4C],
            [0x2B, 0x14, 0x1A, 0x08, 0x15, 0x17, 0x1C, 0x18, 0x0C, 0x12, 0x13, 0x2F, 0x30, 0x31, 0x4B],
            [0x39, 0x04, 0x16, 0x07, 0x09, 0x0A, 0x0B, 0x0D, 0x0E, 0x0F, 0x33, 0x34, 0, 0x28, 0x4E],
            [0xE1, 0x1D, 0x1B, 0x06, 0x19, 0x05, 0x11, 0x10, 0x36, 0x37, 0x38, 0xE5, 0, 0x52, 0x4D],
            [0xE0, 0xE3, 0xE2, 0, 0, 0x2C, 0, 0, 0, 0xE4, 0, 0, 0x50, 0x51, 0x4F],
        ];
        var normal = keys.ToDictionary(k => k.Id, k =>
        {
            var at = IndexOf(k.Id);
            return (KeyFunction)new KeyAction(codes[at % Rows][at / Rows]);
        });
        normal["5,8"] = new BoardAction(BoardFunction.Fn);
        normal[KeyboardModel.KnobPress] = new MediaAction(MediaKey.Mute);
        normal[KeyboardModel.KnobLeft] = new MediaAction(MediaKey.VolumeDown);
        normal[KeyboardModel.KnobRight] = new MediaAction(MediaKey.VolumeUp);

        return new KeyboardModel
        {
            Id = "aula-f75-lite",
            Name = "AULA F75",
            Keys = keys,
            Knob = new PhysicalKey(KeyboardModel.KnobPress, 13.9, 0, 2.1),
            Width = 16,
            Height = 6.25,
            Layers = ["Основной", "С зажатым Fn"],
            Defaults =
            [
                normal,
                new Dictionary<string, KeyFunction>
                {
                    ["0,0"] = new BoardAction(BoardFunction.Defaults),
                    ["0,2"] = new MediaAction(MediaKey.BrightnessDown),
                    ["0,3"] = new MediaAction(MediaKey.BrightnessUp),
                    ["0,8"] = new MediaAction(MediaKey.PreviousTrack),
                    ["0,9"] = new MediaAction(MediaKey.PlayPause),
                    ["0,10"] = new MediaAction(MediaKey.NextTrack),
                    ["0,11"] = new MediaAction(MediaKey.Mute),
                    ["0,12"] = new MediaAction(MediaKey.VolumeDown),
                    ["0,13"] = new MediaAction(MediaKey.VolumeUp),
                    ["1,0"] = new BoardAction(BoardFunction.Pair),
                    ["1,1"] = new BoardAction(BoardFunction.Bluetooth1),
                    ["1,2"] = new BoardAction(BoardFunction.Bluetooth2),
                    ["1,3"] = new BoardAction(BoardFunction.Bluetooth3),
                    ["1,14"] = new KeyAction(0x49),
                    ["2,7"] = new KeyAction(0x46),
                    ["2,8"] = new KeyAction(0x47),
                    ["2,9"] = new KeyAction(0x48),
                    ["3,2"] = new BoardAction(BoardFunction.Socd),
                    ["4,14"] = new KeyAction(0x4A),
                    ["5,1"] = new BoardAction(BoardFunction.WinLock),
                },
            ],
            Functions = Enum.GetValues<BoardFunction>(),
            Media = [.. Enum.GetValues<MediaKey>().Where(m => MediaCodes.Contains(m))],
            SpareCodes = [.. Enumerable.Range(Rubidum.Keys.F13, 8).Select(c => (byte)c)],
            HasSocd = true,
            SocdPairs = 4,
        };
    }
}

public sealed class AulaF75Profile : CompiledProfile
{
    public byte[][] Keymap { get; } = [new byte[AulaF75LiteDriver.KeyCount], new byte[AulaF75LiteDriver.KeyCount]];

    /// <summary>lite_config_t of the firmware.</summary>
    public byte[] Config { get; } = new byte[15];
}

internal sealed class AulaF75Connection(IHidChannel channel, AulaF75LiteDriver driver) : IKeyboardConnection
{
    private const byte Tag = 0xF7;
    private const int Data = 8, Room = 24, SocdOn = 3, WinLock = 4;

    private readonly SemaphoreSlim _gate = new(1);
    private TaskCompletionSource<byte[]>? _reply;
    private byte _waitingFor;
    private byte[]? _written;

    public KeyboardInfo Info { get; private set; } = new("", "", null);

    public event Action<int, bool>? AppKey;

    public async Task StartAsync(CancellationToken cancel)
    {
        channel.Received += OnReceived;
        channel.Start();
        var info = await AskAsync(0x01, [], null, cancel).ConfigureAwait(false);
        if (info[Data + 1] != AulaF75LiteDriver.Layers || info[Data + 2] != AulaF75LiteDriver.Rows || info[Data + 3] != AulaF75LiteDriver.Columns || info[Data + 4] != 15)
        {
            throw new NotSupportedException($"Прошивка lite версии {info[Data]} не подходит к этой версии rubidum.");
        }
        Info = new KeyboardInfo(driver.Model.Name, $"lite {info[Data]}", null);
    }

    public async Task<LiveState> WriteAsync(CompiledProfile profile, CancellationToken cancel)
    {
        var wanted = (AulaF75Profile)profile;
        for (byte layer = 0; layer < AulaF75LiteDriver.Layers; layer++)
        {
            for (var start = 0; start < AulaF75LiteDriver.KeyCount; start += Room)
            {
                var n = Math.Min(Room, AulaF75LiteDriver.KeyCount - start);
                var part = wanted.Keymap[layer][start..(start + n)];
                byte[] where = [layer, (byte)start, (byte)n];
                var now = await AskAsync(0x02, where, null, cancel).ConfigureAwait(false);
                if (!now.AsSpan(Data, n).SequenceEqual(part))
                {
                    await AskAsync(0x03, where, part, cancel).ConfigureAwait(false);
                }
            }
        }

        var config = (byte[])wanted.Config.Clone();
        var there = (await AskAsync(0x04, [], null, cancel).ConfigureAwait(false)).AsSpan(Data, config.Length).ToArray();
        if (_written is not null)
        {
            // SOCD and the Win lock also have keys of their own: what was switched there stays, unless it is being changed here.
            foreach (var i in (int[])[SocdOn, WinLock])
            {
                if (config[i] == _written[i])
                {
                    config[i] = there[i];
                }
            }
        }
        if (!there.AsSpan().SequenceEqual(config))
        {
            await AskAsync(0x05, [], config, cancel).ConfigureAwait(false);
        }
        _written = config;
        return StateOf(config);
    }

    public async Task<LiveState> ReadStateAsync(CancellationToken cancel) =>
        StateOf((await AskAsync(0x04, [], null, cancel).ConfigureAwait(false)).AsSpan(Data, 15));

    public async Task<IReadOnlyList<string>> ReadKeysAsync(CancellationToken cancel)
    {
        var r = await AskAsync(0x07, [], null, cancel).ConfigureAwait(false);
        var down = new List<string>();
        for (var i = 0; i < AulaF75LiteDriver.KeyCount; i++)
        {
            if ((r[Data + i / AulaF75LiteDriver.Rows] >> i % AulaF75LiteDriver.Rows & 1) != 0)
            {
                down.Add(AulaF75LiteDriver.KeyAt(i));
            }
        }
        return down;
    }

    public ValueTask DisposeAsync()
    {
        channel.Received -= OnReceived;
        return channel.DisposeAsync();
    }

    private static LiveState StateOf(ReadOnlySpan<byte> config) => new(config[SocdOn] != 0, config[WinLock] != 0);

    private async Task<byte[]> AskAsync(byte command, byte[] arguments, byte[]? data, CancellationToken cancel)
    {
        var packet = new byte[32];
        packet[0] = Tag;
        packet[1] = command;
        arguments.CopyTo(packet, 2);
        data?.CopyTo(packet, Data);

        await _gate.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                var reply = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
                _waitingFor = command;
                Volatile.Write(ref _reply, reply);
                try
                {
                    await channel.SendAsync(packet, cancel).ConfigureAwait(false);
                    var r = await reply.Task.WaitAsync(TimeSpan.FromMilliseconds(400), cancel).ConfigureAwait(false);
                    return r[7] == 0 ? r : throw new IOException($"Клавиатура отклонила команду {command:X2} (ответ {r[7]:X2}).");
                }
                catch (TimeoutException) when (attempt < 2)
                {
                    // every command only sets or reads a state, so repeating one is harmless
                }
                finally
                {
                    Volatile.Write(ref _reply, null);
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private void OnReceived(byte[] packet)
    {
        if (packet.Length < 32 || packet[0] != Tag)
        {
            return; // an answer to some other program
        }
        if (packet[1] == 0x80)
        {
            AppKey?.Invoke(packet[3], packet[4] != 0);
        }
        else if (packet[1] == _waitingFor)
        {
            Volatile.Read(ref _reply)?.TrySetResult(packet);
        }
    }
}

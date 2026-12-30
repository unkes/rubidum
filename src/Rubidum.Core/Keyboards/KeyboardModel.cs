namespace Rubidum;

/// <summary>A key on the drawing, in units of one key.</summary>
public sealed record PhysicalKey(string Id, double X, double Y, double Width = 1);

/// <summary>What a keyboard looks like and can do. The window is drawn from this alone.</summary>
public sealed class KeyboardModel
{
    public const string KnobPress = "knob", KnobLeft = "knob-left", KnobRight = "knob-right";

    public required string Id { get; init; }

    public required string Name { get; init; }

    public required IReadOnlyList<PhysicalKey> Keys { get; init; }

    /// <summary>Where the knob is, if there is one. Its actions are the three Knob* keys.</summary>
    public PhysicalKey? Knob { get; init; }

    public required double Width { get; init; }

    public required double Height { get; init; }

    public required IReadOnlyList<string> Layers { get; init; }

    /// <summary>By layer, then key. A key missing on a layer above the first does what it does on the first.</summary>
    public required IReadOnlyList<IReadOnlyDictionary<string, KeyFunction>> Defaults { get; init; }

    public required IReadOnlyList<BoardFunction> Functions { get; init; }

    public required IReadOnlyList<MediaKey> Media { get; init; }

    /// <summary>Codes of keys no one has, for actions that have to work without the cable.</summary>
    public required IReadOnlyList<byte> SpareCodes { get; init; }

    public bool HasSocd { get; init; }

    public int SocdPairs { get; init; }

    public KeyFunction DefaultFor(int layer, string key) =>
        Defaults[layer].TryGetValue(key, out var action) ? action
        : layer > 0 ? new SameAsBaseAction()
        : new DisabledAction();

    public bool HasKey(int layer, string key) =>
        layer == 0 || key is not (KnobLeft or KnobRight);
}

/// <summary>A profile in the form one keyboard understands.</summary>
public abstract class CompiledProfile
{
    /// <summary>Keys the keyboard reports on its own channel, by their number there.</summary>
    public Dictionary<int, HostAction> AppKeys { get; } = [];

    /// <summary>Keys it reports as one of the spare key codes.</summary>
    public Dictionary<byte, HostAction> SpareKeys { get; } = [];

    /// <summary>(layer, key) of actions that cannot be told apart from another one.</summary>
    public List<(int Layer, string Key)> Conflicts { get; } = [];
}

public sealed record KeyboardInfo(string Name, string Firmware, int? Battery);

/// <summary>What can also be changed on the keyboard itself.</summary>
public sealed record LiveState(bool Socd, bool WinLock);

public enum MatchResult
{
    No,
    Yes,
    OtherFirmware,
    Receiver,
}

/// <summary>Support for one kind of keyboard. Adding another means adding one of these to <see cref="Drivers"/>.</summary>
public interface IKeyboardDriver
{
    KeyboardModel Model { get; }

    /// <summary>"vid_xxxx&amp;pid_xxxx" of everything <see cref="Match"/> wants to see.</summary>
    IReadOnlyList<string> DeviceIds { get; }

    MatchResult Match(HidInterface device);

    CompiledProfile Compile(Profile profile);

    /// <summary>
    /// For checking the switches: every key only reports itself, so nothing is typed, and chatter is let through.
    /// Everything else stays as the profile has it.
    /// </summary>
    CompiledProfile CompileSwitchCheck(Profile profile);

    /// <summary>The key an <see cref="IKeyboardConnection.AppKey"/> number belongs to.</summary>
    string KeyOf(int number);

    Task<IKeyboardConnection> ConnectAsync(IHidChannel channel, CancellationToken cancel);
}

public interface IKeyboardConnection : IAsyncDisposable
{
    KeyboardInfo Info { get; }

    /// <summary>A key from <see cref="CompiledProfile.AppKeys"/> went down or up.</summary>
    event Action<int, bool>? AppKey;

    /// <summary>Writes what differs. Returns the state the keyboard is in afterwards.</summary>
    Task<LiveState> WriteAsync(CompiledProfile profile, CancellationToken cancel);

    Task<LiveState> ReadStateAsync(CancellationToken cancel);

    /// <summary>Ids of the keys that are down right now.</summary>
    Task<IReadOnlyList<string>> ReadKeysAsync(CancellationToken cancel);
}

public static class Drivers
{
    public static readonly IReadOnlyList<IKeyboardDriver> All = [new AulaF75LiteDriver()];
}

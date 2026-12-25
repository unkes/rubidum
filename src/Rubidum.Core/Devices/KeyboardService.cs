using System.Threading.Channels;

namespace Rubidum;

public enum LinkState
{
    /// <summary>No keyboard we know is there.</summary>
    None,

    /// <summary>Only its receiver: it can be typed on, but not set up.</summary>
    Wireless,

    OtherFirmware,
    Connected,
    Failed,
}

public sealed record KeyboardStatus(LinkState Link, KeyboardInfo? Info = null, string? Problem = null);

/// <summary>Finds the keyboard, keeps it told what it should do, and passes on what it reports. Works on its own thread.</summary>
public sealed class KeyboardService : IAsyncDisposable
{
    private readonly IKeyboardDriver _driver;
    private readonly Func<List<HidInterface>> _list;
    private readonly Func<HidInterface, IHidChannel> _open;
    private readonly CancellationTokenSource _stop = new();
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly Task _loop;
    private DeviceWatcher? _watcher;
    private volatile IKeyboardConnection? _connection;
    private volatile bool _lost;
    private volatile CompiledProfile? _wanted;
    private volatile CompiledProfile? _done;

    public KeyboardService(IKeyboardDriver driver, Func<List<HidInterface>>? list = null, Func<HidInterface, IHidChannel>? open = null)
    {
        _driver = driver;
        _list = list ?? (() => Hid.List(driver.DeviceIds));
        _open = open ?? Hid.Open;
        _loop = Task.Run(RunAsync);
    }

    public KeyboardStatus Status { get; private set; } = new(LinkState.None);

    public event Action<KeyboardStatus>? StatusChanged;

    public event Action<int, bool>? AppKey;

    /// <summary>The profile is on the keyboard now.</summary>
    public event Action<CompiledProfile, LiveState>? Written;

    /// <summary>Nothing is on its way to the keyboard.</summary>
    public bool Settled => _connection is not null && _wanted == _done;

    /// <summary>From now on the keyboard should do this; it is written at once, or as soon as it is there.</summary>
    public void Want(CompiledProfile profile)
    {
        _wanted = profile;
        _wake.Writer.TryWrite(true);
    }

    /// <summary>Writes everything again, e.g. after the keyboard has been reset with its own key.</summary>
    public void WriteAgain()
    {
        _done = null;
        _wake.Writer.TryWrite(true);
    }

    public async Task<LiveState?> ReadStateAsync() => await ReadAsync(c => c.ReadStateAsync(_stop.Token)).ConfigureAwait(false);

    public async Task<IReadOnlyList<string>?> ReadKeysAsync() => await ReadAsync(c => c.ReadKeysAsync(_stop.Token)).ConfigureAwait(false);

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _loop.ConfigureAwait(false);
        _stop.Dispose();
    }

    private async Task<T?> ReadAsync<T>(Func<IKeyboardConnection, Task<T>> read) where T : class
    {
        try
        {
            return _connection is { } c ? await read(c).ConfigureAwait(false) : null;
        }
        catch (Exception e) when (IsLinkError(e))
        {
            return null; // the loop notices on its own
        }
    }

    private static bool IsLinkError(Exception e) =>
        e is IOException or TimeoutException or OperationCanceledException or ObjectDisposedException or UnauthorizedAccessException or NotSupportedException;

    private async Task RunAsync()
    {
        _watcher = new DeviceWatcher(() => _wake.Writer.TryWrite(true));
        try
        {
            while (true)
            {
                await StepAsync().ConfigureAwait(false);
                using var pause = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                pause.CancelAfter(Status.Link == LinkState.Failed || !_watcher.Works ? 3000 : 60000); // Windows says when something is plugged in
                try
                {
                    await _wake.Reader.ReadAsync(pause.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!_stop.IsCancellationRequested)
                {
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _watcher.Dispose();
            await CloseAsync().ConfigureAwait(false);
        }
    }

    private async Task StepAsync()
    {
        try
        {
            if (_connection is not null && _lost)
            {
                await CloseAsync().ConfigureAwait(false);
                Report(new KeyboardStatus(LinkState.None)); // even if it is back already: what was held has to be let go
            }
            if (_connection is null && !await FindAsync().ConfigureAwait(false))
            {
                return;
            }
            var wanted = _wanted;
            if (wanted is not null && wanted != _done)
            {
                var state = await _connection!.WriteAsync(wanted, _stop.Token).ConfigureAwait(false);
                _done = wanted;
                Written?.Invoke(wanted, state);
            }
        }
        catch (Exception e) when (IsLinkError(e) && !_stop.IsCancellationRequested)
        {
            await CloseAsync().ConfigureAwait(false);
            Report(new KeyboardStatus(LinkState.Failed, null, e is TimeoutException ? "Клавиатура не отвечает." : e.Message));
        }
    }

    private async Task<bool> FindAsync()
    {
        var link = LinkState.None;
        foreach (var device in _list())
        {
            switch (_driver.Match(device))
            {
                case MatchResult.Yes:
                    var channel = _open(device);
                    _lost = false;
                    channel.Closed += () =>
                    {
                        _lost = true;
                        _wake.Writer.TryWrite(true);
                    };
                    var connection = await _driver.ConnectAsync(channel, _stop.Token).ConfigureAwait(false);
                    connection.AppKey += (key, down) => AppKey?.Invoke(key, down);
                    _connection = connection;
                    _done = null;
                    Report(new KeyboardStatus(LinkState.Connected, connection.Info));
                    return true;
                case MatchResult.OtherFirmware:
                    link = LinkState.OtherFirmware;
                    break;
                case MatchResult.Receiver when link == LinkState.None:
                    link = LinkState.Wireless;
                    break;
            }
        }
        Report(new KeyboardStatus(link));
        return false;
    }

    private async Task CloseAsync()
    {
        if (_connection is { } c)
        {
            _connection = null;
            await c.DisposeAsync().ConfigureAwait(false);
        }
    }

    private void Report(KeyboardStatus status)
    {
        if (status != Status)
        {
            Status = status;
            StatusChanged?.Invoke(status);
        }
    }
}

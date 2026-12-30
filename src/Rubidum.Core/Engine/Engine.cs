using System.Diagnostics;
using System.Text.Json;

namespace Rubidum;

/// <summary>
/// Holds the user's document and makes the keyboard and this program act on it. The document belongs to one thread, the
/// window's: change it there, then call <see cref="Commit"/>. Everything else works on copies.
/// </summary>
public sealed class Engine : IAsyncDisposable
{
    private readonly Store _store;
    private readonly IKeyboardDriver _driver;
    private readonly Action<Action> _post;
    private readonly Timer _save;
    private readonly DesktopListener? _desktop;
    private volatile Dictionary<Guid, Macro> _macros = [];
    private volatile Dictionary<byte, HostAction> _spareKeys = [];
    private volatile Dictionary<int, HostAction> _appKeys = [];
    private volatile string? _unsaved;
    private string _program = "";
    private Guid _sent;
    private volatile CompiledProfile? _check;
    private volatile CompiledProfile? _onKeyboard;

    /// <param name="post">Runs something on the document's thread.</param>
    /// <param name="desktop">False: no hot keys and no switching by program (tests).</param>
    public Engine(Store store, IKeyboardDriver driver, IInputSender sender, Action<Action> post, KeyboardService? service = null, bool desktop = true, Action<string, string>? launch = null)
    {
        _store = store;
        _driver = driver;
        _post = post;
        _save = new Timer(_ => Flush());
        Document = store.Load();
        Data = Document.For(driver.Model);
        if (store.Problem is { } p)
        {
            Problems.Add(p);
        }

        Runner = new ActionRunner(sender, id => _macros.GetValueOrDefault(id)) { Launch = launch };
        Runner.Problem += text => _post(() => Report(text));
        Runner.ProfileWanted += id => _post(() => Select(id));
        _spareKeys = new(Data.Written);

        Keyboard = service ?? new KeyboardService(driver);
        Keyboard.AppKey += (key, down) =>
        {
            if (IsChecking)
            {
                var ms = Now;
                _post(() => SwitchMoved?.Invoke(_driver.KeyOf(key), down, ms));
            }
            Act(new Trigger(false, key), _appKeys.GetValueOrDefault(key), down);
        };
        Keyboard.Written += (profile, state) =>
        {
            _appKeys = profile.AppKeys;
            _onKeyboard = profile;
            if (IsChecking)
            {
                _post(() =>
                {
                    Adopt(state);
                    SwitchCheckChanged?.Invoke();
                });
                return;
            }
            _spareKeys = profile.SpareKeys;
            _post(() => OnWritten(profile, state));
        };
        Keyboard.StatusChanged += status =>
        {
            if (status.Link != LinkState.Connected)
            {
                Runner.ReleaseAll();
                _post(StopSwitchCheck);
            }
            _post(() => StatusChanged?.Invoke());
        };

        if (desktop)
        {
            _desktop = new DesktopListener();
            _desktop.Key += (code, down) => Act(new Trigger(true, code), _spareKeys.GetValueOrDefault(code), down);
            _desktop.Taken += code => _post(() => Report($"Клавишу {Keys.LabelOf(code)} уже заняла другая программа. Действия на ней не сработают."));
            _desktop.ProgramChanged += name => _post(() => OnProgram(name));
            _program = DesktopListener.CurrentProgram;
            _desktop.Listen(_spareKeys.Keys);
        }
        Apply();
    }

    public Document Document { get; private set; }

    public KeyboardData Data { get; private set; }

    public KeyboardModel Model => _driver.Model;

    public string File => _store.File;

    public KeyboardService Keyboard { get; }

    public ActionRunner Runner { get; }

    /// <summary>Said while no one was listening yet.</summary>
    public List<string> Problems { get; } = [];

    /// <summary>The profile in force: the chosen one, or the one belonging to the program in front.</summary>
    public Profile Current
    {
        get
        {
            var own = Document.Options.SwitchProfiles && _program != "" && !IsMe(_program)
                ? Data.Profiles.Find(p => p.Programs.Contains(_program, StringComparer.OrdinalIgnoreCase))
                : null;
            return own ?? Data.ActiveProfile;
        }
    }

    public event Action? StatusChanged;

    /// <summary>The profile in force or one of its settings changed other than through the window.</summary>
    public event Action? ProfileChanged;

    public event Action<string>? Problem;

    /// <summary>During a check of the switches: key, down, time in ms.</summary>
    public event Action<string, bool, double>? SwitchMoved;

    /// <summary>A check of the switches has really begun, or is over.</summary>
    public event Action? SwitchCheckChanged;

    /// <summary>Asked for, though the keyboard may not have been told yet.</summary>
    public bool IsCheckWanted => _check is not null;

    /// <summary>The keyboard types nothing now: each key only says what its contact does.</summary>
    public bool IsChecking => _check is { } check && check == _onKeyboard;

    /// <summary>In ms, on the clock of <see cref="SwitchMoved"/>.</summary>
    public double Now => Clock();

    internal Func<double> Clock { get; set; } = () => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

    /// <summary>
    /// The keyboard is no use for anything else until <see cref="StopSwitchCheck"/>, so do not leave it like this.
    /// Losing the cable and ending the program stop it too.
    /// </summary>
    public void StartSwitchCheck()
    {
        if (_check is null && Keyboard.Status.Link == LinkState.Connected)
        {
            _check = _driver.CompileSwitchCheck(Current);
            Keyboard.Want(_check);
            SwitchCheckChanged?.Invoke();
        }
    }

    public void StopSwitchCheck()
    {
        if (_check is not null)
        {
            _check = null;
            Apply();
            SwitchCheckChanged?.Invoke();
        }
    }

    /// <summary>Call after any change to the document.</summary>
    public void Commit()
    {
        Save();
        Apply();
    }

    public void Select(Guid profile)
    {
        if (Data.Active != profile && Data.Profiles.Exists(p => p.Id == profile))
        {
            Data.Active = profile;
            Commit();
            ProfileChanged?.Invoke();
        }
    }

    /// <summary>The document as text, to go back to or to export.</summary>
    public string Snapshot() => JsonSerializer.Serialize(Document, Store.Json);

    /// <summary>Takes over a whole document, e.g. an imported one.</summary>
    public void Replace(Document document)
    {
        document.For(Model);
        var written = Data.Written;
        Document = document;
        Data = document.For(Model);
        Data.Written = written; // that is what this keyboard was told, not the one the file comes from
        foreach (var profile in Data.Profiles)
        {
            profile.Tidy(Model);
        }
        Commit();
        ProfileChanged?.Invoke();
    }

    /// <summary>Looks whether SOCD or the Win lock was switched on the keyboard itself.</summary>
    public async Task LookAtKeyboardAsync()
    {
        if (_check is null && await Keyboard.ReadStateAsync().ConfigureAwait(false) is { } state)
        {
            _post(() =>
            {
                if (Keyboard.Settled) // otherwise this may be older than the last change here
                {
                    Adopt(state);
                }
            });
        }
    }

    public void Flush()
    {
        if (Interlocked.Exchange(ref _unsaved, null) is { } text)
        {
            try
            {
                _store.Write(text);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _post(() => Report($"Не удалось сохранить настройки: {e.Message}"));
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _desktop?.Dispose();
        if (_check is not null)
        {
            _check = null;
            Apply();
            for (var i = 0; i < 100 && Keyboard.Status.Link == LinkState.Connected && !Keyboard.Settled; i++)
            {
                await Task.Delay(10).ConfigureAwait(false); // or the keyboard would stay mute
            }
        }
        Runner.ReleaseAll(spareToo: true);
        Runner.Macros.StopAll();
        await Keyboard.DisposeAsync().ConfigureAwait(false);
        await _save.DisposeAsync().ConfigureAwait(false);
        Flush();
    }

    private static bool IsMe(string program) => program.Equals(Path.GetFileName(Environment.ProcessPath), StringComparison.OrdinalIgnoreCase);

    private void Save()
    {
        _unsaved = Snapshot();
        _save.Change(400, Timeout.Infinite);
    }

    private void Apply()
    {
        _macros = JsonSerializer.Deserialize<List<Macro>>(JsonSerializer.Serialize(Document.Macros, Store.Json), Store.Json)!.ToDictionary(m => m.Id);
        if (_check is not null)
        {
            return; // done when the check is over
        }
        var profile = Current;
        _sent = profile.Id;
        Keyboard.Want(_driver.Compile(profile));
    }

    private void Act(Trigger trigger, HostAction? action, bool down)
    {
        if (!down)
        {
            Runner.Release(trigger);
        }
        else if (action is not null)
        {
            Runner.Press(trigger, action);
        }
    }

    private void OnWritten(CompiledProfile profile, LiveState state)
    {
        _desktop?.Listen(profile.SpareKeys.Keys);
        if (!SameActions(Data.Written, profile.SpareKeys))
        {
            Data.Written = new(profile.SpareKeys);
            Save();
        }
        Adopt(state);
    }

    private static bool SameActions(Dictionary<byte, HostAction> a, Dictionary<byte, HostAction> b) =>
        a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var other) && other.Equals(p.Value));

    private void Adopt(LiveState state)
    {
        var profile = Current;
        if (profile.Id != _sent || (profile.Game.Socd == state.Socd && profile.Game.WinLock == state.WinLock))
        {
            return;
        }
        profile.Game.Socd = state.Socd;
        profile.Game.WinLock = state.WinLock;
        Save();
        ProfileChanged?.Invoke();
    }

    internal void OnProgram(string name)
    {
        _program = name;
        if (Current.Id != _sent)
        {
            Apply();
            ProfileChanged?.Invoke();
        }
    }

    private void Report(string text)
    {
        if (Problem is { } listeners)
        {
            listeners(text);
        }
        else
        {
            Problems.Add(text);
        }
    }
}

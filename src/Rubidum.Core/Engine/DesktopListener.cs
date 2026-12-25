using System.Runtime.InteropServices;
using System.Text;

namespace Rubidum;

/// <summary>
/// Hears two things from Windows: the spare keys, and which program is in front.
/// The keys are asked for one by one with RegisterHotKey. There is no keyboard hook on purpose: a hook would sit in the
/// way of every key typed in any program.
/// </summary>
public sealed class DesktopListener : IDisposable
{
    private const uint Quit = 0x0012, Update = 0x8001, HotKey = 0x0312, NoRepeat = 0x4000;

    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private readonly HashSet<byte> _registered = [];
    private readonly HashSet<byte> _held = [];
    private readonly ForegroundProc _foreground;
    private volatile byte[] _wanted = [];
    private uint _threadId;

    public DesktopListener()
    {
        _foreground = (_, _, window, _, _, _, _) => ProgramChanged?.Invoke(ProgramOf(window));
        _thread = new Thread(Run) { IsBackground = true, Name = "desktop", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        _ready.Wait();
    }

    /// <summary>A spare key went down or up.</summary>
    public event Action<byte, bool>? Key;

    /// <summary>File name of the program now in front, or "".</summary>
    public event Action<string>? ProgramChanged;

    /// <summary>Another program has already taken this key.</summary>
    public event Action<byte>? Taken;

    public static string CurrentProgram => ProgramOf(GetForegroundWindow());

    public void Listen(IEnumerable<byte> codes)
    {
        _wanted = [.. codes];
        PostThreadMessage(_threadId, Update, 0, 0);
    }

    public void Dispose()
    {
        PostThreadMessage(_threadId, Quit, 0, 0);
        _thread.Join(1000);
        _ready.Dispose();
    }

    private void Run()
    {
        _threadId = GetCurrentThreadId();
        PeekMessage(out _, 0, 0, 0, 0); // creates the queue
        var hook = SetWinEventHook(3, 3, 0, _foreground, 0, 0, 0);
        _ready.Set();
        while (true)
        {
            // Windows does not report a hot key's release, so while one is held it is looked at every few ms.
            MsgWaitForMultipleObjectsEx(0, 0, _held.Count > 0 ? 4 : -1, 0x04FF, 4);
            while (PeekMessage(out var m, 0, 0, 0, 1))
            {
                if (m.Message == Quit)
                {
                    Register([]);
                    UnhookWinEvent(hook);
                    return;
                }
                if (m.Message == Update)
                {
                    Register(_wanted);
                }
                else if (m.Message == HotKey)
                {
                    var code = (byte)(m.WParam >> 4);
                    if (_held.Add(code))
                    {
                        Key?.Invoke(code, true);
                    }
                }
                else
                {
                    DispatchMessage(ref m);
                }
            }
            foreach (var code in _held.Where(c => GetAsyncKeyState(VirtualKey(c)) >= 0).ToArray())
            {
                _held.Remove(code);
                Key?.Invoke(code, false);
            }
        }
    }

    private void Register(byte[] codes)
    {
        foreach (var code in _registered.Except(codes).ToArray())
        {
            for (var mods = 0; mods < 16; mods++)
            {
                UnregisterHotKey(0, code << 4 | mods);
            }
            _registered.Remove(code);
        }
        foreach (var code in codes.Except(_registered).ToArray())
        {
            var ok = true;
            for (var mods = 0; mods < 16; mods++) // whatever else is held
            {
                ok &= RegisterHotKey(0, code << 4 | mods, (uint)mods | NoRepeat, (uint)VirtualKey(code));
            }
            _registered.Add(code);
            if (!ok)
            {
                Taken?.Invoke(code);
            }
        }
    }

    private static int VirtualKey(byte code) => 0x7C + code - Keys.F13;

    private static string ProgramOf(nint window)
    {
        if (window == 0 || GetWindowThreadProcessId(window, out var id) == 0)
        {
            return "";
        }
        var process = OpenProcess(0x1000, false, id);
        if (process == 0)
        {
            return "";
        }
        var path = new StringBuilder(1024);
        var length = path.Capacity;
        var ok = QueryFullProcessImageName(process, 0, path, ref length);
        CloseHandle(process);
        return ok ? Path.GetFileName(path.ToString()) : "";
    }

    private delegate void ForegroundProc(nint hook, uint e, nint window, int o, int child, uint thread, uint time);

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public nint Window;
        public uint Message;
        public nint WParam, LParam;
        public uint Time;
        public int X, Y;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint window, int id);

    [DllImport("user32.dll", EntryPoint = "PeekMessageW")]
    private static extern bool PeekMessage(out Msg message, nint window, uint min, uint max, uint remove);

    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static extern nint DispatchMessage(ref Msg message);

    [DllImport("user32.dll", EntryPoint = "PostThreadMessageW")]
    private static extern bool PostThreadMessage(uint thread, uint message, nint w, nint l);

    [DllImport("user32.dll")]
    private static extern uint MsgWaitForMultipleObjectsEx(uint count, nint handles, int ms, uint mask, uint flags);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern nint SetWinEventHook(uint min, uint max, nint module, ForegroundProc proc, uint process, uint thread, uint flags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(nint hook);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll")]
    private static extern nint OpenProcess(uint access, bool inherit, uint id);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    private static extern bool QueryFullProcessImageName(nint process, uint flags, StringBuilder name, ref int size);
}

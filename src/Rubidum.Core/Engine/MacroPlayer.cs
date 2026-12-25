using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Rubidum;

/// <summary>Plays macros, each on its own thread. Whatever happens, no key stays down afterwards.</summary>
public sealed class MacroPlayer(IInputSender sender)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, (MacroMode Mode, CancellationTokenSource Stop)> _running = [];

    /// <summary>Raised when a macro starts or ends.</summary>
    public event Action? Changed;

    public IReadOnlyList<Guid> Running
    {
        get
        {
            lock (_lock)
            {
                return [.. _running.Keys];
            }
        }
    }

    /// <summary>The macro's key went down.</summary>
    public void Press(Macro macro)
    {
        CancellationTokenSource stop;
        lock (_lock)
        {
            if (_running.TryGetValue(macro.Id, out var playing))
            {
                if (macro.Mode == MacroMode.Toggle)
                {
                    playing.Stop.Cancel();
                }
                return;
            }
            if (macro.Steps.Count == 0)
            {
                return;
            }
            stop = new CancellationTokenSource();
            _running[macro.Id] = (macro.Mode, stop);
        }
        new Thread(() => Play(macro, stop)) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "macro" }.Start();
        Changed?.Invoke();
    }

    /// <summary>The macro's key went up.</summary>
    public void Release(Guid macro)
    {
        lock (_lock)
        {
            if (_running.TryGetValue(macro, out var playing) && playing.Mode == MacroMode.WhileHeld)
            {
                playing.Stop.Cancel();
            }
        }
    }

    public void Stop(Guid macro)
    {
        lock (_lock)
        {
            if (_running.TryGetValue(macro, out var playing))
            {
                playing.Stop.Cancel();
            }
        }
    }

    public void StopAll()
    {
        lock (_lock)
        {
            foreach (var playing in _running.Values)
            {
                playing.Stop.Cancel();
            }
        }
    }

    private void Play(Macro macro, CancellationTokenSource stop)
    {
        var keys = new HashSet<byte>();
        var buttons = new HashSet<MouseButton>();
        using var clock = new Pace(stop.Token);
        try
        {
            var rounds = macro.Mode switch
            {
                MacroMode.Once => 1,
                MacroMode.Repeat => Math.Max(1, macro.Times),
                _ => int.MaxValue,
            };
            for (var i = 0; i < rounds; i++)
            {
                if (i > 0)
                {
                    clock.Wait(Math.Max(1, macro.Pause)); // never faster than the programs that have to read it
                }
                foreach (var step in macro.Steps)
                {
                    stop.Token.ThrowIfCancellationRequested();
                    Do(step, clock, keys, buttons);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            foreach (var key in keys)
            {
                sender.Key(key, false);
            }
            foreach (var button in buttons)
            {
                sender.Mouse(button, false);
            }
            lock (_lock)
            {
                _running.Remove(macro.Id);
                stop.Dispose();
            }
            Changed?.Invoke();
        }
    }

    private void Do(MacroStep step, Pace clock, HashSet<byte> keys, HashSet<MouseButton> buttons)
    {
        switch (step)
        {
            case KeyStep { Code: >= Keys.F13 and <= Keys.F20 }:
                break; // may be the very key that starts a macro
            case KeyStep k:
                if (k.Stroke != Stroke.Up)
                {
                    keys.Add(k.Code);
                    sender.Key(k.Code, true);
                }
                if (k.Stroke == Stroke.Tap)
                {
                    clock.Wait(k.Hold);
                }
                if (k.Stroke != Stroke.Down)
                {
                    sender.Key(k.Code, false);
                    keys.Remove(k.Code);
                }
                break;
            case MouseStep m:
                if (m.Stroke != Stroke.Up)
                {
                    buttons.Add(m.Button);
                    sender.Mouse(m.Button, true);
                }
                if (m.Stroke == Stroke.Tap)
                {
                    clock.Wait(m.Hold);
                }
                if (m.Stroke != Stroke.Down)
                {
                    sender.Mouse(m.Button, false);
                    buttons.Remove(m.Button);
                }
                break;
            case WheelStep w:
                sender.Wheel(w.Clicks);
                break;
            case DelayStep d:
                clock.Wait(d.Ms);
                break;
            case TextStep t:
                sender.Text(t.Text);
                break;
        }
    }

    /// <summary>
    /// Waits to well under a millisecond where Thread.Sleep would take up to 16. Each wait counts from the end of the
    /// last one, so a long macro does not drift.
    /// </summary>
    private sealed class Pace : IDisposable
    {
        private readonly CancellationToken _stop;
        private readonly TimerHandle _timer = new();
        private readonly WaitHandle[] _either;
        private long _at = Stopwatch.GetTimestamp();

        public Pace(CancellationToken stop)
        {
            _stop = stop;
            _either = [stop.WaitHandle, _timer];
        }

        public void Wait(int ms)
        {
            if (ms > 0)
            {
                var now = Stopwatch.GetTimestamp();
                _at = Math.Max(_at, now - Stopwatch.Frequency / 500) + ms * Stopwatch.Frequency / 1000; // at most 2 ms short
                if (_at > now)
                {
                    _timer.Set((_at - now) * 10_000_000 / Stopwatch.Frequency);
                    WaitHandle.WaitAny(_either);
                }
            }
            _stop.ThrowIfCancellationRequested();
        }

        public void Dispose() => _timer.Dispose();
    }

    private sealed class TimerHandle : WaitHandle
    {
        public TimerHandle()
        {
            var handle = CreateWaitableTimerEx(0, null, 2, 0x1F0003); // high resolution
            SafeWaitHandle = handle.IsInvalid ? CreateWaitableTimerEx(0, null, 0, 0x1F0003) : handle;
        }

        public void Set(long ticks)
        {
            var due = -ticks;
            SetWaitableTimer(SafeWaitHandle, ref due, 0, 0, 0, false);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateWaitableTimerExW")]
        private static extern SafeWaitHandle CreateWaitableTimerEx(nint security, string? name, uint flags, uint access);

        [DllImport("kernel32.dll")]
        private static extern bool SetWaitableTimer(SafeWaitHandle timer, ref long due, int period, nint routine, nint argument, bool resume);
    }
}

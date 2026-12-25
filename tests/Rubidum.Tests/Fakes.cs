using System.Diagnostics;

namespace Rubidum.Tests;

/// <summary>Answers like the lite firmware (src/keyboards/aula-f75/lite/app.c).</summary>
internal sealed class FakeF75 : IHidChannel
{
    public static readonly HidInterface Device = new("fake", 0x258A, 0x010C, 0xFF60, 0x61, 33, 33, "AULA F75 Lite");

    public byte[][] Keymap = [new byte[90], new byte[90]];
    public byte[] Config = [3, 20, 1, 0, 0, 0xAA, 0xA9, 4, 7, 0x1A, 0x16, 0, 0, 0, 0];
    public byte[] Down = new byte[15];
    public int KeymapWrites, ConfigWrites, IgnoreNext;
    public bool Disposed;

    public FakeF75()
    {
        var factory = (AulaF75Profile)new AulaF75LiteDriver().Compile(new Profile());
        Keymap = [(byte[])factory.Keymap[0].Clone(), (byte[])factory.Keymap[1].Clone()];
    }

    public event Action<byte[]>? Received;

    public event Action? Closed;

    public void Start()
    {
    }

    public Task SendAsync(byte[] p, CancellationToken cancel)
    {
        if (Disposed)
        {
            throw new IOException("gone");
        }
        if (IgnoreNext > 0)
        {
            IgnoreNext--;
            return Task.CompletedTask;
        }
        var r = (byte[])p.Clone();
        r[7] = Run(r);
        Task.Run(() =>
        {
            Received?.Invoke([1, 2, 3, .. new byte[29]]); // another program's packet
            Received?.Invoke(r);
        }, cancel);
        return Task.CompletedTask;
    }

    public void Press(int index, bool down) => Received?.Invoke([0xF7, 0x80, 0, (byte)index, (byte)(down ? 1 : 0), .. new byte[27]]);

    public void Unplug()
    {
        Disposed = true;
        Closed?.Invoke();
    }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }

    private byte Run(byte[] p)
    {
        var data = p.AsSpan(8);
        switch (p[1])
        {
            case 1:
                new byte[] { 1, 2, 6, 15, 15, 0, 0 }.CopyTo(data);
                return 0;
            case 2 or 3:
                if (p[2] > 1 || p[4] > 24 || p[3] + p[4] > 90)
                {
                    return 1;
                }
                var part = Keymap[p[2]].AsSpan(p[3], p[4]);
                if (p[1] == 2)
                {
                    part.CopyTo(data);
                }
                else
                {
                    data[..p[4]].CopyTo(part);
                    KeymapWrites++;
                }
                return 0;
            case 4:
                Config.CopyTo(data);
                return 0;
            case 5:
                if (data[0] > 200 || data[1] > 200 || data[2] is 0 or > 2 || data[3] > 1 || data[4] > 1)
                {
                    return 1;
                }
                Config = data[..15].ToArray();
                ConfigWrites++;
                return 0;
            case 7:
                Down.CopyTo(data);
                return 0;
            default:
                return 0xFF;
        }
    }
}

internal sealed class FakeInput : IInputSender
{
    private readonly long _start = Stopwatch.GetTimestamp();
    private readonly List<(double Ms, string What)> _log = [];

    public string Log
    {
        get
        {
            lock (_log)
            {
                return string.Join(" ", _log.Select(l => l.What));
            }
        }
    }

    public double[] Times
    {
        get
        {
            lock (_log)
            {
                return [.. _log.Select(l => l.Ms)];
            }
        }
    }

    public int Count(string what)
    {
        lock (_log)
        {
            return _log.Count(l => l.What == what);
        }
    }

    public void Key(byte code, bool down) => Add((down ? "+" : "-") + Keys.LabelOf(code));

    public void Mouse(MouseButton button, bool down) => Add((down ? "+" : "-") + button);

    public void Wheel(int clicks) => Add($"wheel{clicks}");

    public void Text(string text) => Add($"\"{text}\"");

    private void Add(string what)
    {
        lock (_log)
        {
            _log.Add((Stopwatch.GetElapsedTime(_start).TotalMilliseconds, what));
        }
    }
}

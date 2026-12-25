using System.Runtime.InteropServices;

namespace Rubidum;

public interface IInputSender
{
    void Key(byte code, bool down);

    void Mouse(MouseButton button, bool down);

    void Wheel(int clicks);

    void Text(string text);
}

/// <summary>Presses keys through Windows. By scan code, which is what games look at.</summary>
public sealed class WindowsInput : IInputSender
{
    private const uint Extended = 1, Up = 2, Unicode = 4, ScanCode = 8;

    public void Key(byte code, bool down)
    {
        if (Keys.Find(code) is not { } key)
        {
            return;
        }
        var flags = (down ? 0 : Up) | (key.Extended ? Extended : 0);
        Send(key.Vk != 0
            ? new Input { Type = 1, Keyboard = new() { Vk = key.Vk, Scan = key.Scan, Flags = flags } }
            : new Input { Type = 1, Keyboard = new() { Scan = key.Scan, Flags = flags | ScanCode } });
    }

    public void Mouse(MouseButton button, bool down)
    {
        var (flag, data) = button switch
        {
            MouseButton.Left => (0x0002u, 0),
            MouseButton.Right => (0x0008u, 0),
            MouseButton.Middle => (0x0020u, 0),
            MouseButton.Back => (0x0080u, 1),
            _ => (0x0080u, 2),
        };
        Send(new Input { Type = 0, Mouse = new() { Flags = down ? flag : flag << 1, Data = data } });
    }

    public void Wheel(int clicks) => Send(new Input { Type = 0, Mouse = new() { Flags = 0x0800, Data = clicks * 120 } });

    public void Text(string text)
    {
        foreach (var c in text.ReplaceLineEndings("\n"))
        {
            if (c == '\n')
            {
                Key(0x28, true);
                Key(0x28, false);
            }
            else
            {
                Send(new Input { Type = 1, Keyboard = new() { Scan = c, Flags = Unicode } },
                    new Input { Type = 1, Keyboard = new() { Scan = c, Flags = Unicode | Up } });
            }
        }
    }

    private static void Send(params Input[] inputs) => SendInput(inputs.Length, inputs, Marshal.SizeOf<Input>());

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SendInput(int count, Input[] inputs, int size);

    [StructLayout(LayoutKind.Explicit)]
    private struct Input
    {
        [FieldOffset(0)]
        public int Type;

        [FieldOffset(8)]
        public MouseInput Mouse;

        [FieldOffset(8)]
        public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X, Y, Data;
        public uint Flags, Time;
        public nint Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort Vk, Scan;
        public uint Flags, Time;
        public nint Extra;
    }
}

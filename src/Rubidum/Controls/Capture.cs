using System.Windows.Interop;

namespace Rubidum.Ui;

/// <summary>Hands every key pressed in this program's windows to one listener instead of the controls. Sees nothing of other programs.</summary>
internal sealed class Capture : IDisposable
{
    private static Capture? _current;
    private readonly Action<byte, bool> _key;
    private readonly Action? _ended;
    private bool _over;

    /// <param name="ended">Also called when another capture takes over.</param>
    public Capture(Action<byte, bool> key, Action? ended = null)
    {
        _current?.Dispose();
        _current = this;
        _key = key;
        _ended = ended;
        ComponentDispatcher.ThreadPreprocessMessage += OnMessage;
    }

    public void Dispose()
    {
        if (_over)
        {
            return;
        }
        _over = true;
        ComponentDispatcher.ThreadPreprocessMessage -= OnMessage;
        if (_current == this)
        {
            _current = null;
        }
        _ended?.Invoke();
    }

    private void OnMessage(ref MSG m, ref bool handled)
    {
        if (m.message is not (0x100 or 0x101 or 0x104 or 0x105))
        {
            return;
        }
        handled = true;
        var bits = m.lParam.ToInt64();
        if (Keys.FromScan((ushort)(bits >> 16 & 0xFF), (bits >> 24 & 1) != 0) is { } key)
        {
            _key(key.Code, m.message is 0x100 or 0x104);
        }
    }
}

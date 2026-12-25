namespace Rubidum;

/// <summary>Turns key presses into the steps of a macro.</summary>
public sealed class MacroRecorder(bool pauses)
{
    private readonly List<MacroStep> _steps = [];
    private readonly HashSet<byte> _down = [];
    private double? _last;

    public int Count => _steps.Count;

    public void Add(byte code, bool down, double ms)
    {
        if (down ? !_down.Add(code) : !_down.Remove(code))
        {
            return; // Windows repeats a held key; and one held from before the recording has only a release
        }
        var gap = _last is { } last ? (int)Math.Round(ms - last) : 0;
        _last = ms;
        if (!down && _steps.Count > 0 && _steps[^1] is KeyStep { Stroke: Stroke.Down } k && k.Code == code)
        {
            _steps[^1] = k with { Stroke = Stroke.Tap, Hold = pauses ? gap : 20 };
            return;
        }
        if (gap > 0 && pauses)
        {
            _steps.Add(new DelayStep(gap));
        }
        _steps.Add(new KeyStep(code, down ? Stroke.Down : Stroke.Up));
    }

    public List<MacroStep> Finish()
    {
        foreach (var code in _down)
        {
            _steps.Add(new KeyStep(code, Stroke.Up));
        }
        _down.Clear();
        return _steps;
    }
}

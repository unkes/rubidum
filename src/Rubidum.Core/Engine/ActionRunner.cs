using System.ComponentModel;
using System.Diagnostics;

namespace Rubidum;

/// <summary>A key this program acts on: one of the keyboard's own numbers, or a spare key code.</summary>
public readonly record struct Trigger(bool Spare, int Number);

/// <summary>Does what keys are set to do.</summary>
public sealed class ActionRunner(IInputSender sender, Func<Guid, Macro?> macros)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<Trigger, HostAction> _down = [];

    public MacroPlayer Macros { get; } = new(sender);

    public Action<string, string>? Launch { get; init; }

    public event Action<string>? Problem;

    public event Action<Guid>? ProfileWanted;

    public void Press(Trigger trigger, HostAction action)
    {
        Release(trigger); // in case an earlier release got lost
        lock (_lock)
        {
            _down[trigger] = action;
        }
        switch (action)
        {
            case ShortcutAction s:
                foreach (var key in s.Keys)
                {
                    sender.Key(key, true);
                }
                break;
            case MacroAction m when macros(m.Macro) is { } macro:
                Macros.Press(macro);
                break;
            case LaunchAction l:
                Task.Run(() => Start(l));
                break;
            case TextAction t:
                Task.Run(() => sender.Text(t.Text));
                break;
            case ProfileAction p:
                ProfileWanted?.Invoke(p.Profile);
                break;
        }
    }

    public void Release(Trigger trigger)
    {
        HostAction? action;
        lock (_lock)
        {
            if (!_down.Remove(trigger, out action))
            {
                return;
            }
        }
        switch (action)
        {
            case ShortcutAction s:
                foreach (var key in s.Keys.Reverse())
                {
                    sender.Key(key, false);
                }
                break;
            case MacroAction m:
                Macros.Release(m.Macro);
                break;
        }
    }

    /// <summary>The cable is gone, and with it the releases of whatever is held.</summary>
    public void ReleaseAll(bool spareToo = false)
    {
        Trigger[] held;
        lock (_lock)
        {
            held = [.. _down.Keys.Where(t => spareToo || !t.Spare)];
        }
        foreach (var trigger in held)
        {
            Release(trigger);
        }
    }

    private void Start(LaunchAction action)
    {
        try
        {
            if (Launch is not null)
            {
                Launch(action.Target, action.Arguments);
                return;
            }
            var target = Environment.ExpandEnvironmentVariables(action.Target.Trim().Trim('"'));
            var info = new ProcessStartInfo(target, action.Arguments) { UseShellExecute = true };
            if (Path.IsPathFullyQualified(target) && Path.GetDirectoryName(target) is { } folder && File.Exists(target))
            {
                info.WorkingDirectory = folder;
            }
            Process.Start(info)?.Dispose();
        }
        catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException or ArgumentException)
        {
            Problem?.Invoke($"Не удалось открыть «{action.Target}»: {e.Message}");
        }
    }
}

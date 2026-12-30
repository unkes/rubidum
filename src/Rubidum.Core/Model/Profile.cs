namespace Rubidum;

/// <summary>One changed key.</summary>
public sealed class Assignment
{
    public int Layer { get; set; }

    public string Key { get; set; } = "";

    public KeyFunction Action { get; set; } = new DisabledAction();

    /// <summary>
    /// For a <see cref="HostAction"/>: which of the model's spare key codes the keyboard sends for it.
    /// Those also arrive over the air. Without one, the keyboard reports the key on its own channel, which needs the cable.
    /// </summary>
    public int? Slot { get; set; }
}

public enum SocdMode
{
    LastWins,
    Neutral,
}

public sealed record SocdPair(byte First, byte Second);

public sealed class GameSettings
{
    /// <summary>What the two times below can be set to: steps of this, from one step up to these.</summary>
    public const double StepMs = 0.4, MostReleaseMs = 10, MostLockMs = 40;

    public bool Socd { get; set; }

    public SocdMode SocdMode { get; set; }

    public List<SocdPair> SocdPairs { get; set; } = [new(0x04, 0x07), new(0x1A, 0x16)];

    public bool WinLock { get; set; }

    /// <summary>How long a contact must be open before the key counts as let go, ms.</summary>
    public double ReleaseMs { get; set; } = 1.2;

    /// <summary>How long a contact is ignored after each change, ms. Hides chatter, delays nothing.</summary>
    public double LockMs { get; set; } = 8;
}

public sealed class Profile
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = "Основной";

    /// <summary>File names of programs this profile switches on for, e.g. "cs2.exe".</summary>
    public List<string> Programs { get; set; } = [];

    public List<Assignment> Assignments { get; set; } = [];

    public GameSettings Game { get; set; } = new();

    public Assignment? Find(int layer, string key) => Assignments.Find(b => b.Layer == layer && b.Key == key);

    /// <summary>Gives a key an action; null takes it back to the keyboard's default.</summary>
    public void Set(KeyboardModel model, int layer, string key, KeyFunction? action)
    {
        var assignment = Find(layer, key);
        if (action is null || action.Equals(model.DefaultFor(layer, key)))
        {
            if (assignment is not null)
            {
                Assignments.Remove(assignment);
            }
        }
        else if (assignment is null)
        {
            Assignments.Add(new Assignment { Layer = layer, Key = key, Action = action, Slot = action is HostAction ? FreeSlot(model) : null });
        }
        else
        {
            var wasHost = assignment.Action is HostAction;
            assignment.Action = action;
            assignment.Slot = action is not HostAction ? null : wasHost ? assignment.Slot : FreeSlot(model, assignment);
        }
        Tidy(model);
    }

    /// <summary>Turns "also works without the cable" on or off. False: no spare code is left.</summary>
    public bool SetWireless(KeyboardModel model, Assignment assignment, bool on)
    {
        assignment.Slot = on ? assignment.Slot ?? FreeSlot(model, assignment) : null;
        Tidy(model);
        return !on || assignment.Slot is not null;
    }

    public int SlotsUsed => Assignments.Count(b => b.Slot is not null);

    private bool SlotTaken(KeyboardModel model, int slot, Assignment? except) =>
        Assignments.Any(b => b != except && (b.Slot == slot || b.Action is KeyAction k && k.Code == model.SpareCodes[slot]));

    private int? FreeSlot(KeyboardModel model, Assignment? except = null)
    {
        for (var i = 0; i < model.SpareCodes.Count; i++)
        {
            if (!SlotTaken(model, i, except))
            {
                return i;
            }
        }
        return null;
    }

    /// <summary>
    /// Keeps slots unique, clear of keys that are really set to such a code, and in use where the keyboard could not
    /// tell two actions apart: the same key with and without Fn.
    /// </summary>
    public void Tidy(KeyboardModel model)
    {
        foreach (var b in Assignments)
        {
            if (b.Action is not HostAction || b.Slot < 0 || b.Slot >= model.SpareCodes.Count)
            {
                b.Slot = null;
            }
            if (b.Slot is { } slot && SlotTaken(model, slot, b))
            {
                b.Slot = null;
                b.Slot = FreeSlot(model, b);
            }
        }
        foreach (var pair in Assignments.Where(b => b.Action is HostAction && b.Slot is null).GroupBy(b => b.Key).Where(g => g.Count() > 1))
        {
            var last = pair.Last();
            last.Slot = FreeSlot(model, last);
        }
    }
}

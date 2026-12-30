namespace Rubidum;

/// <param name="StillDoubled">Keys no setting helps: their switch or its socket has to be looked at.</param>
public sealed record SwitchAdvice(double ReleaseMs, double LockMs, IReadOnlyList<string> StillDoubled);

/// <summary>
/// Collects what the contacts of the switches really did, recorded with the keyboard's chatter filter all but off, and
/// works out what the keyboard would have made of it with other settings.
/// </summary>
public sealed class SwitchCheck
{
    /// <summary>A contact that is back sooner than this has chattered: no finger is that quick.</summary>
    public const double Pause = 25;

    /// <summary>The keyboard reports an open contact this much later than a closed one, on average.</summary>
    private const double UpLate = 0.6;

    private const double LockMargin = 2;

    private readonly Dictionary<string, List<Contact>> _keys = [];

    /// <summary>From closing to opening; End is infinite while the key is down.</summary>
    private readonly record struct Contact(double Start, double End);

    public IReadOnlyCollection<string> Pressed => _keys.Keys;

    /// <returns>Whether this is a finger pressing the key, not chatter and not a release.</returns>
    public bool Add(string key, bool down, double ms)
    {
        if (!_keys.TryGetValue(key, out var contacts))
        {
            if (!down)
            {
                return false; // held since before the check
            }
            _keys[key] = contacts = [];
        }
        var held = IsHeld(key);
        if (down)
        {
            if (held)
            {
                if (ms - contacts[^1].Start <= Pause)
                {
                    return false;
                }
                contacts[^1] = contacts[^1] with { End = Math.Max(contacts[^1].Start, ms - 2 * Pause) }; // its release was lost on the way
            }
            contacts.Add(new Contact(ms, double.PositiveInfinity));
            return contacts.Count == 1 || ms - contacts[^2].End > Pause;
        }
        if (held)
        {
            contacts[^1] = contacts[^1] with { End = Math.Max(contacts[^1].Start, ms - UpLate) };
        }
        return false;
    }

    /// <summary>Everything about a key, e.g. because it has got another switch.</summary>
    public void Forget(string key) => _keys.Remove(key);

    /// <summary>The check stops here: whatever is still down counts as let go.</summary>
    public void LetGo(double ms)
    {
        foreach (var key in _keys.Keys)
        {
            Add(key, false, ms);
        }
    }

    public bool IsHeld(string key) => _keys.TryGetValue(key, out var contacts) && contacts.Count > 0 && double.IsPositiveInfinity(contacts[^1].End);

    /// <summary>How often the key was meant to be pressed.</summary>
    public int Presses(string key) => _keys.TryGetValue(key, out var contacts) ? Split(contacts).Count() : 0;

    /// <summary>How many presses too many the keyboard would report with these settings.</summary>
    public int Extra(string key, double releaseMs, double lockMs) =>
        _keys.TryGetValue(key, out var contacts) ? Extra(Chattered(contacts), releaseMs, lockMs) : 0;

    public IReadOnlyList<string> Doubled(double releaseMs, double lockMs) => [.. _keys.Keys.Where(k => Extra(k, releaseMs, lockMs) > 0)];

    /// <summary>Settings no lower than these that end the double presses. Null: there are none.</summary>
    public SwitchAdvice? Advise(double releaseMs, double lockMs)
    {
        var doubled = Doubled(releaseMs, lockMs);
        if (doubled.Count == 0)
        {
            return null;
        }
        var (release, protect) = (releaseMs, lockMs);
        foreach (var key in doubled)
        {
            if (AdviseFor(Chattered(_keys[key]), releaseMs, lockMs) is { } own)
            {
                release = Math.Max(release, own.Release);
                protect = Math.Max(protect, own.Lock);
            }
        }
        return new SwitchAdvice(release, protect, Doubled(release, protect));
    }

    /// <summary>The lock is raised first, because it delays nothing.</summary>
    private static (double Release, double Lock)? AdviseFor(List<List<Contact>> presses, double releaseMs, double lockMs)
    {
        for (var release = releaseMs; release <= GameSettings.MostReleaseMs + 0.01; release += GameSettings.StepMs)
        {
            for (var protect = lockMs; protect <= GameSettings.MostLockMs + 0.01; protect += GameSettings.StepMs)
            {
                if (Extra(presses, release, protect) > 0)
                {
                    continue;
                }
                var saferRelease = release > releaseMs ? Math.Min(GameSettings.MostReleaseMs, release + GameSettings.StepMs) : release;
                var saferLock = protect > lockMs ? Math.Min(GameSettings.MostLockMs, protect + LockMargin) : protect;
                return Extra(presses, saferRelease, saferLock) == 0 ? (Round(saferRelease), Round(saferLock)) : (Round(release), Round(protect));
            }
        }
        return null;
    }

    private static int Extra(List<List<Contact>> presses, double releaseMs, double lockMs) =>
        presses.Sum(p => Math.Max(0, Count(p, releaseMs, lockMs) - 1));

    /// <summary>The presses during which the contact opened: only those can be counted twice.</summary>
    private static List<List<Contact>> Chattered(List<Contact> contacts) => [.. Split(contacts).Where(p => p.Count > 1)];

    private static double Round(double ms) => Math.Round(Math.Round(ms / GameSettings.StepMs) * GameSettings.StepMs, 1);

    /// <summary>One group of contacts for each time a finger went down.</summary>
    private static IEnumerable<List<Contact>> Split(List<Contact> contacts)
    {
        var press = new List<Contact>();
        foreach (var c in contacts)
        {
            if (press.Count > 0 && c.Start - press[^1].End > Pause)
            {
                yield return press;
                press = [];
            }
            press.Add(c);
        }
        yield return press;
    }

    /// <summary>What the firmware does (debounce() in its scan.c), on recorded contacts: the presses it would report.</summary>
    private static int Count(List<Contact> press, double releaseMs, double lockMs)
    {
        var count = 0;
        var down = false;
        var lockedUntil = double.NegativeInfinity;
        for (var i = 0; i < press.Count; i++)
        {
            var seen = Math.Max(press[i].Start, lockedUntil);
            if (!down && seen < press[i].End)
            {
                down = true;
                count++;
                lockedUntil = seen + lockMs;
            }
            var opened = Math.Max(press[i].End, lockedUntil);
            var closed = i + 1 < press.Count ? press[i + 1].Start : double.PositiveInfinity;
            if (down && closed - opened >= releaseMs)
            {
                down = false;
                lockedUntil = opened + releaseMs + lockMs;
            }
        }
        return count;
    }
}

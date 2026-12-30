namespace Rubidum;

public enum Keystroke
{
    /// <summary>Not a key of the text: Shift, F1 and the like.</summary>
    Other,
    Right,
    Wrong,
}

/// <param name="Shift">Needs Shift, whichever.</param>
public sealed record Letter(char Char, string Key, bool Shift);

/// <summary>
/// Leads through a check of the switches: first a text that needs every letter key a few times, then the keys no text
/// needs. The keyboard types nothing meanwhile, so what a key would type is worked out here, as Russian, whatever
/// layout Windows is set to.
/// </summary>
public sealed class TypingCheck
{
    /// <summary>A key counts as checked after this many presses, and after this many if it had failed before.</summary>
    public const int Times = 2, TimesAgain = 5;

    public const string Text =
        """
        Привет! В субботу, 12 июля, мы съездили на юг: 345 км за 6 часов.
        Объехали рынок, взяли щенка-хаски и ящик груш, это ещё 78 или 90 штук.
        Рыжий щенок Эльф съел 5 груш, разбил фонарь и улёгся в чайный куст.
        По дороге дети решали примеры: 4+3=7, 8-2=6, 9+0=9, 3*1=3.
        Фото улиц лежат в папке Отпуск\Юг\Улицы\Лучшее. Вернулись в 22:47.
        Цена поездки - 10% зарплаты, но эмоций хватит на год. Жду в гости! Фёдор.

        """;

    /// <summary>Key code, then what the key types without Shift and with it.</summary>
    private static readonly (byte First, string Plain, string Shifted)[] Layout =
    [
        (0x04, "фисвуапршолдьтщзйкыегмцчня", "ФИСВУАПРШОЛДЬТЩЗЙКЫЕГМЦЧНЯ"), // A to Z
        (0x1E, "1234567890", "!\"№;%:?*()"),
        (0x28, "\n", "\n"),
        (0x2C, " -=хъ\\", " _+ХЪ/"),
        (0x33, "жэёбю.", "ЖЭЁБЮ,"),
    ];

    private readonly SwitchCheck _switches;
    private readonly Dictionary<char, Letter> _letters = [];
    private readonly HashSet<string> _typing;
    private readonly HashSet<string> _silent = [];
    private readonly List<string> _shifts;
    private readonly List<string> _all;
    private readonly Dictionary<string, int> _rest = [];
    private bool _withoutShift, _shiftSilent;

    public TypingCheck(KeyboardModel model, SwitchCheck switches)
    {
        _switches = switches;
        _all = [.. model.Keys.Select(k => k.Id)];
        var byCode = new Dictionary<byte, string>();
        foreach (var key in _all)
        {
            if (model.DefaultFor(0, key) is KeyAction k)
            {
                byCode.TryAdd(k.Code, key);
            }
        }
        foreach (var (first, plain, shifted) in Layout)
        {
            for (var i = 0; i < plain.Length; i++)
            {
                if (byCode.TryGetValue((byte)(first + i), out var key))
                {
                    _letters.TryAdd(plain[i], new Letter(plain[i], key, false));
                    _letters.TryAdd(shifted[i], new Letter(shifted[i], key, true));
                }
            }
        }
        _typing = [.. _letters.Values.Select(l => l.Key)];
        _shifts = [.. ((byte[])[Keys.LeftShift, 0xE5]).Where(byCode.ContainsKey).Select(c => byCode[c])];
        Letters = [.. Text.ReplaceLineEndings("\n").Where(_letters.ContainsKey).Select(c => _letters[c])];
    }

    public IReadOnlyList<Letter> Letters { get; }

    /// <summary>How many letters are typed.</summary>
    public int Position { get; private set; }

    public Letter? Next => Position < Letters.Count ? Letters[Position] : null;

    /// <summary>The last key was not the one asked for.</summary>
    public bool IsWrong { get; private set; }

    /// <summary>Keys said not to answer.</summary>
    public IReadOnlyCollection<string> Silent => _silent;

    /// <summary>Once the text is typed: what is left to press, and how often it takes in all.</summary>
    public IReadOnlyDictionary<string, int> Rest => _rest;

    public bool IsDone => Next is null && _rest.Keys.All(k => Left(k) == 0);

    /// <summary>What to press now, for showing it on the drawing.</summary>
    public IReadOnlyCollection<string> Wanted =>
        Next is not { } next ? [.. _rest.Keys.Where(k => Left(k) > 0)]
        : next.Shift && !_shiftSilent && !_shifts.Any(_switches.IsHeld) ? [next.Key, .. _shifts]
        : [next.Key];

    /// <summary>The letter a key types without Shift, or null.</summary>
    public char? LetterOf(string key) => _letters.Values.FirstOrDefault(l => l.Key == key && !l.Shift && char.IsLetter(l.Char)) is { } l ? char.ToUpper(l.Char) : null;

    /// <summary>How many more times a key of <see cref="Rest"/> has to be pressed.</summary>
    public int Left(string key) => _silent.Contains(key) ? 0 : Math.Max(0, _rest.GetValueOrDefault(key) - _switches.Presses(key));

    /// <summary>A finger pressed a key. The <see cref="SwitchCheck"/> has been told already.</summary>
    public Keystroke Press(string key)
    {
        if (_silent.Remove(key) && Next is null)
        {
            _rest[key] = _switches.Presses(key) - 1 + TimesAgain; // it does answer: look closer
        }
        if (_shifts.Contains(key))
        {
            _shiftSilent = false;
        }
        if (Next is not { } next || !_typing.Contains(key))
        {
            return Keystroke.Other;
        }
        var noShift = next.Shift && !_shiftSilent && !_shifts.Any(_switches.IsHeld);
        if (key != next.Key || noShift)
        {
            _withoutShift = key == next.Key;
            IsWrong = true;
            return Keystroke.Wrong;
        }
        Advance();
        return Keystroke.Right;
    }

    /// <summary>The key asked for does not answer, or none of those left. It goes on without them.</summary>
    public void Skip()
    {
        if (Next is not { } next)
        {
            _silent.UnionWith(_rest.Keys.Where(k => _switches.Presses(k) == 0));
            _rest.Clear();
            return;
        }
        if (_withoutShift)
        {
            _shiftSilent = true; // the key itself has answered; which Shift is to blame shows at the end
        }
        else
        {
            _silent.Add(next.Key);
        }
        Advance();
    }

    /// <summary>These are to be tried again, as if they had never been pressed.</summary>
    public void Again(IEnumerable<string> keys)
    {
        foreach (var key in _rest.Keys.Where(k => Left(k) == 0).ToList())
        {
            _rest.Remove(key);
        }
        foreach (var key in keys)
        {
            _switches.Forget(key);
            _silent.Remove(key);
            if (Next is null)
            {
                _rest[key] = TimesAgain;
            }
        }
    }

    private void Advance()
    {
        do
        {
            Position++;
        }
        while (Next is { } next && _silent.Contains(next.Key));
        IsWrong = _withoutShift = false;
        if (Next is null)
        {
            foreach (var key in _all.Where(k => !_silent.Contains(k) && _switches.Presses(k) < Times))
            {
                _rest[key] = Times;
            }
        }
    }
}

namespace Rubidum;

/// <summary>A key as USB numbers it, and what Windows needs to press it.</summary>
/// <param name="Vk">Only for the few keys Windows cannot tell apart by scan code.</param>
public sealed record KeyInfo(byte Code, string Label, string Name, string Group, ushort Scan, bool Extended = false, ushort Vk = 0);

public static class Keys
{
    public const byte LeftCtrl = 0xE0, LeftShift = 0xE1, LeftAlt = 0xE2, LeftWin = 0xE3;
    public const byte F13 = 0x68, F20 = 0x6F;

    public static readonly IReadOnlyList<KeyInfo> All = Build();

    private static readonly Dictionary<byte, KeyInfo> ByCode = All.ToDictionary(k => k.Code);
    private static readonly Dictionary<(ushort, bool), KeyInfo> ByScan = BuildScans();

    public static KeyInfo? Find(byte code) => ByCode.GetValueOrDefault(code);

    public static string LabelOf(byte code) => Find(code)?.Label ?? $"0x{code:X2}";

    public static string NameOf(byte code) => Find(code)?.Name ?? $"0x{code:X2}";

    /// <summary>From the lParam of WM_KEYDOWN: scan code and the "extended" bit.</summary>
    public static KeyInfo? FromScan(ushort scan, bool extended) => ByScan.GetValueOrDefault((scan, extended));

    public static bool IsModifier(byte code) => code is >= 0xE0 and <= 0xE7;

    private static Dictionary<(ushort, bool), KeyInfo> BuildScans()
    {
        var map = new Dictionary<(ushort, bool), KeyInfo>();
        foreach (var k in All)
        {
            map.TryAdd((k.Scan, k.Extended), k);
        }
        map[(0x54, false)] = ByCode[0x46]; // Print Screen with Alt held
        map[(0x36, true)] = ByCode[0xE5];  // some layouts mark the right Shift as extended
        return map;
    }

    private static List<KeyInfo> Build()
    {
        var keys = new List<KeyInfo>();
        ushort[] letters =
        [
            0x1E, 0x30, 0x2E, 0x20, 0x12, 0x21, 0x22, 0x23, 0x17, 0x24, 0x25, 0x26, 0x32,
            0x31, 0x18, 0x19, 0x10, 0x13, 0x1F, 0x14, 0x16, 0x2F, 0x11, 0x2D, 0x15, 0x2C,
        ];
        for (var i = 0; i < 26; i++)
        {
            var s = ((char)('A' + i)).ToString();
            keys.Add(new((byte)(0x04 + i), s, s, "Буквы", letters[i]));
        }
        for (var i = 0; i < 10; i++)
        {
            var s = ((i + 1) % 10).ToString();
            keys.Add(new((byte)(0x1E + i), s, s, "Цифры и знаки", (ushort)(0x02 + i)));
        }
        void Add(string group, params (byte Code, string Label, string Name, ushort Scan, bool Ext)[] list) =>
            keys.AddRange(list.Select(k => new KeyInfo(k.Code, k.Label, k.Name, group, k.Scan, k.Ext)));

        Add("Цифры и знаки",
            (0x2D, "-", "Минус", 0x0C, false), (0x2E, "=", "Равно", 0x0D, false), (0x2F, "[", "[", 0x1A, false),
            (0x30, "]", "]", 0x1B, false), (0x31, "\\", "Обратная косая", 0x2B, false), (0x33, ";", "Точка с запятой", 0x27, false),
            (0x34, "'", "Апостроф", 0x28, false), (0x35, "`", "Ё / тильда", 0x29, false), (0x36, ",", "Запятая", 0x33, false),
            (0x37, ".", "Точка", 0x34, false), (0x38, "/", "Косая черта", 0x35, false), (0x64, "ISO \\", "Клавиша у левого Shift", 0x56, false));
        Add("Управление",
            (0x29, "Esc", "Escape", 0x01, false), (0x2B, "Tab", "Tab", 0x0F, false), (0x39, "Caps", "Caps Lock", 0x3A, false),
            (0x2C, "Пробел", "Пробел", 0x39, false), (0x28, "Enter", "Enter", 0x1C, false), (0x2A, "Back", "Backspace", 0x0E, false),
            (0xE1, "Shift", "Левый Shift", 0x2A, false), (0xE5, "Shift", "Правый Shift", 0x36, false),
            (0xE0, "Ctrl", "Левый Ctrl", 0x1D, false), (0xE4, "Ctrl", "Правый Ctrl", 0x1D, true),
            (0xE2, "Alt", "Левый Alt", 0x38, false), (0xE6, "Alt", "Правый Alt", 0x38, true),
            (0xE3, "Win", "Левый Win", 0x5B, true), (0xE7, "Win", "Правый Win", 0x5C, true), (0x65, "Меню", "Меню", 0x5D, true));
        Add("Навигация",
            (0x52, "↑", "Вверх", 0x48, true), (0x51, "↓", "Вниз", 0x50, true), (0x50, "←", "Влево", 0x4B, true),
            (0x4F, "→", "Вправо", 0x4D, true), (0x49, "Ins", "Insert", 0x52, true), (0x4C, "Del", "Delete", 0x53, true),
            (0x4A, "Home", "Home", 0x47, true), (0x4D, "End", "End", 0x4F, true), (0x4B, "PgUp", "Page Up", 0x49, true),
            (0x4E, "PgDn", "Page Down", 0x51, true));
        keys.Add(new(0x46, "PrtSc", "Print Screen", "Навигация", 0x37, true, 0x2C));
        keys.Add(new(0x47, "ScrLk", "Scroll Lock", "Навигация", 0x46));
        keys.Add(new(0x48, "Pause", "Pause", "Навигация", 0x45, false, 0x13));
        for (var i = 0; i < 10; i++)
        {
            keys.Add(new((byte)(0x3A + i), $"F{i + 1}", $"F{i + 1}", "F1–F20", (ushort)(0x3B + i)));
        }
        keys.Add(new(0x44, "F11", "F11", "F1–F20", 0x57));
        keys.Add(new(0x45, "F12", "F12", "F1–F20", 0x58));
        for (var i = 0; i < 8; i++)
        {
            keys.Add(new((byte)(F13 + i), $"F{i + 13}", $"F{i + 13}", "F1–F20", (ushort)(0x64 + i)));
        }
        keys.Add(new(0x53, "Num", "Num Lock", "Цифровой блок", 0x45, true, 0x90));
        Add("Цифровой блок",
            (0x54, "Num /", "Num /", 0x35, true), (0x55, "Num *", "Num *", 0x37, false), (0x56, "Num -", "Num -", 0x4A, false),
            (0x57, "Num +", "Num +", 0x4E, false), (0x58, "Num Enter", "Num Enter", 0x1C, true), (0x63, "Num .", "Num .", 0x53, false));
        ushort[] pad = [0x4F, 0x50, 0x51, 0x4B, 0x4C, 0x4D, 0x47, 0x48, 0x49, 0x52];
        for (var i = 0; i < 10; i++)
        {
            var s = $"Num {(i + 1) % 10}";
            keys.Add(new((byte)(0x59 + i), s, s, "Цифровой блок", pad[i]));
        }
        return keys;
    }
}

public enum MediaKey
{
    Mute, VolumeUp, VolumeDown, NextTrack, PreviousTrack, Stop, PlayPause, FastForward, Rewind,
    BrightnessUp, BrightnessDown, Mail, Calculator, Explorer, Search, BrowserHome, Back, Forward, Refresh, Favorites,
    ShowWindows, Sleep, PowerOff,
}

/// <summary>What a keyboard does by itself; which of them it has is up to its model.</summary>
public enum BoardFunction
{
    Fn, Socd, WinLock, Pair, Bluetooth1, Bluetooth2, Bluetooth3, Defaults,
}

public static class Names
{
    public static string Of(MediaKey key) => key switch
    {
        MediaKey.Mute => "Без звука",
        MediaKey.VolumeUp => "Громче",
        MediaKey.VolumeDown => "Тише",
        MediaKey.NextTrack => "Следующий трек",
        MediaKey.PreviousTrack => "Предыдущий трек",
        MediaKey.Stop => "Стоп",
        MediaKey.PlayPause => "Пуск / пауза",
        MediaKey.FastForward => "Перемотка вперёд",
        MediaKey.Rewind => "Перемотка назад",
        MediaKey.BrightnessUp => "Экран ярче",
        MediaKey.BrightnessDown => "Экран темнее",
        MediaKey.Mail => "Почта",
        MediaKey.Calculator => "Калькулятор",
        MediaKey.Explorer => "Проводник",
        MediaKey.Search => "Поиск",
        MediaKey.BrowserHome => "Домашняя страница",
        MediaKey.Back => "Назад",
        MediaKey.Forward => "Вперёд",
        MediaKey.Refresh => "Обновить",
        MediaKey.Favorites => "Избранное",
        MediaKey.ShowWindows => "Все окна",
        MediaKey.Sleep => "Сон",
        MediaKey.PowerOff => "Выключение",
        _ => key.ToString(),
    };

    public static string Of(BoardFunction f) => f switch
    {
        BoardFunction.Fn => "Fn",
        BoardFunction.Socd => "SOCD вкл / выкл",
        BoardFunction.WinLock => "Блокировка Win",
        BoardFunction.Pair => "Сопряжение",
        BoardFunction.Bluetooth1 => "Bluetooth 1",
        BoardFunction.Bluetooth2 => "Bluetooth 2",
        BoardFunction.Bluetooth3 => "Bluetooth 3",
        BoardFunction.Defaults => "Сброс настроек",
        _ => f.ToString(),
    };
}

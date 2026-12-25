using System.IO;

namespace Rubidum.Ui;

/// <summary>Actions in words.</summary>
internal static class Describe
{
    /// <summary>Fits on a key.</summary>
    public static string Short(Engine engine, KeyFunction action) => action switch
    {
        KeyAction k => Keys.LabelOf(k.Code),
        MediaAction m => m.Key switch
        {
            MediaKey.NextTrack => "След. трек",
            MediaKey.PreviousTrack => "Пред. трек",
            MediaKey.FastForward => "Мотать вперёд",
            MediaKey.Rewind => "Мотать назад",
            MediaKey.BrowserHome => "Домой",
            MediaKey.Calculator => "Кальку-лятор",
            MediaKey.PowerOff => "Выкл. ПК",
            _ => Names.Of(m.Key),
        },
        BoardAction b => b.Function switch
        {
            BoardFunction.Socd => "SOCD",
            BoardFunction.WinLock => "Блок Win",
            BoardFunction.Pair => "Пара",
            BoardFunction.Bluetooth1 => "BT 1",
            BoardFunction.Bluetooth2 => "BT 2",
            BoardFunction.Bluetooth3 => "BT 3",
            BoardFunction.Defaults => "Сброс",
            _ => Names.Of(b.Function),
        },
        DisabledAction => "—",
        ShortcutAction s => string.Join("+", s.Keys.Select(Keys.LabelOf)),
        MacroAction m => engine.Document.FindMacro(m.Macro)?.Name ?? "нет макроса",
        LaunchAction l => NameOf(l.Target),
        TextAction t => $"«{t.Text.ReplaceLineEndings(" ")}»",
        ProfileAction p => engine.Data.Profiles.Find(x => x.Id == p.Profile)?.Name ?? "нет профиля",
        _ => "",
    };

    public static string Long(Engine engine, KeyFunction action) => action switch
    {
        KeyAction k => $"клавиша {Keys.NameOf(k.Code)}",
        MediaAction m => Names.Of(m.Key),
        BoardAction b => Names.Of(b.Function),
        DisabledAction => "отключена",
        SameAsBaseAction => "то же, что без Fn",
        ShortcutAction s => $"сочетание {s.Label}",
        MacroAction => $"макрос «{Short(engine, action)}»",
        LaunchAction => $"открыть {Short(engine, action)}",
        TextAction => $"набрать {Short(engine, action)}",
        ProfileAction => $"профиль «{Short(engine, action)}»",
        _ => "",
    };

    public static string Key(KeyboardModel model, int layer, string key)
    {
        var name = key switch
        {
            KeyboardModel.KnobPress => "Ручка: нажатие",
            KeyboardModel.KnobLeft => "Ручка: влево",
            KeyboardModel.KnobRight => "Ручка: вправо",
            _ => model.DefaultFor(0, key) switch
            {
                KeyAction k => Keys.NameOf(k.Code),
                BoardAction b => Names.Of(b.Function),
                _ => key,
            },
        };
        return layer == 0 ? name : $"Fn + {name}";
    }

    public static string NameOf(string target)
    {
        var t = target.Trim().Trim('"').TrimEnd('\\', '/');
        if (Uri.TryCreate(t, UriKind.Absolute, out var uri) && !uri.IsFile)
        {
            return uri.Host.Length > 0 ? uri.Host.Replace("www.", "") : t;
        }
        var name = Path.GetFileNameWithoutExtension(t);
        return name.Length > 0 ? name : t;
    }
}

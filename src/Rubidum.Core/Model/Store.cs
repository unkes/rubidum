using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rubidum;

public sealed class KeyboardData
{
    public List<Profile> Profiles { get; set; } = [new()];

    public Guid Active { get; set; }

    /// <summary>
    /// What the keyboard was last told: spare key code to action. Away from the cable it keeps sending these,
    /// whatever has been changed here since.
    /// </summary>
    public Dictionary<byte, HostAction> Written { get; set; } = [];

    /// <summary>The user's note on which switches are in it. The keyboard cannot tell.</summary>
    public string Switches { get; set; } = "";

    [JsonIgnore]
    public Profile ActiveProfile => Profiles.Find(p => p.Id == Active) ?? Profiles[0];
}

public sealed class Options
{
    public bool CloseToTray { get; set; } = true;

    public bool SwitchProfiles { get; set; } = true;

    /// <summary>The user has been told where the window goes when it is closed.</summary>
    public bool TrayExplained { get; set; }
}

public sealed class Document
{
    public int Version { get; set; } = 1;

    public Options Options { get; set; } = new();

    public List<Macro> Macros { get; set; } = [];

    public Dictionary<string, KeyboardData> Keyboards { get; set; } = [];

    public KeyboardData For(KeyboardModel model)
    {
        if (!Keyboards.TryGetValue(model.Id, out var data))
        {
            Keyboards[model.Id] = data = new KeyboardData();
        }
        if (data.Profiles.Count == 0)
        {
            data.Profiles.Add(new Profile());
        }
        return data;
    }

    public Macro? FindMacro(Guid id) => Macros.Find(m => m.Id == id);
}

/// <summary>Everything the user has set up, in one readable file.</summary>
public sealed class Store
{
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public Store(string folder)
    {
        Folder = folder;
        File = Path.Combine(folder, "rubidum.json");
    }

    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "rubidum");

    public string Folder { get; }

    public string File { get; }

    /// <summary>Set by <see cref="Load"/> when the file could not be read; it has then been put aside, not overwritten.</summary>
    public string? Problem { get; private set; }

    public Document Load()
    {
        if (!System.IO.File.Exists(File))
        {
            return new Document();
        }
        try
        {
            return Parse(System.IO.File.ReadAllText(File));
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidDataException)
        {
            var aside = Path.Combine(Folder, $"rubidum.broken-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            System.IO.File.Move(File, aside);
            Problem = $"Файл настроек повреждён и отложен как {Path.GetFileName(aside)}. Начинаю с чистого листа.";
            return new Document();
        }
    }

    public static Document Parse(string text)
    {
        var doc = JsonSerializer.Deserialize<Document>(text, Json) ?? throw new InvalidDataException("empty file");
        if (doc.Version > 1)
        {
            throw new InvalidDataException("made by a newer version");
        }
        return doc;
    }

    public void Save(Document doc) => Write(JsonSerializer.Serialize(doc, Json));

    public void Write(string text)
    {
        Directory.CreateDirectory(Folder);
        var fresh = File + ".new";
        System.IO.File.WriteAllText(fresh, text);
        System.IO.File.Move(fresh, File, overwrite: true);
    }
}

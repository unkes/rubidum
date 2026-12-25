using System.Text.Json.Serialization;

namespace Rubidum;

/// <summary>What a key does.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(KeyAction), "key")]
[JsonDerivedType(typeof(MediaAction), "media")]
[JsonDerivedType(typeof(BoardAction), "board")]
[JsonDerivedType(typeof(DisabledAction), "off")]
[JsonDerivedType(typeof(SameAsBaseAction), "base")]
[JsonDerivedType(typeof(ShortcutAction), "shortcut")]
[JsonDerivedType(typeof(MacroAction), "macro")]
[JsonDerivedType(typeof(LaunchAction), "launch")]
[JsonDerivedType(typeof(TextAction), "text")]
[JsonDerivedType(typeof(ProfileAction), "profile")]
public abstract record KeyFunction;

/// <summary>Another key. The keyboard sends it itself, without this program.</summary>
public sealed record KeyAction(byte Code) : KeyFunction;

public sealed record MediaAction(MediaKey Key) : KeyFunction;

public sealed record BoardAction(BoardFunction Function) : KeyFunction;

public sealed record DisabledAction : KeyFunction;

/// <summary>Fn layer only: the same as without Fn.</summary>
public sealed record SameAsBaseAction : KeyFunction;

/// <summary>Carried out by this program, so only while it runs.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(ShortcutAction), "shortcut")]
[JsonDerivedType(typeof(MacroAction), "macro")]
[JsonDerivedType(typeof(LaunchAction), "launch")]
[JsonDerivedType(typeof(TextAction), "text")]
[JsonDerivedType(typeof(ProfileAction), "profile")]
public abstract record HostAction : KeyFunction;

/// <param name="Keys">Modifiers first; held as long as the key is.</param>
public sealed record ShortcutAction(IReadOnlyList<byte> Keys) : HostAction
{
    public bool Equals(ShortcutAction? other) => other is not null && Keys.SequenceEqual(other.Keys);

    public override int GetHashCode() => Keys.Aggregate(17, (h, k) => h * 31 + k);

    [JsonIgnore]
    public string Label => string.Join(" + ", Keys.Select(Rubidum.Keys.LabelOf));
}

public sealed record MacroAction(Guid Macro) : HostAction;

/// <param name="Target">A program, file, folder or web address.</param>
public sealed record LaunchAction(string Target, string Arguments = "") : HostAction;

public sealed record TextAction(string Text) : HostAction;

public sealed record ProfileAction(Guid Profile) : HostAction;

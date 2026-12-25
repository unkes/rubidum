using System.Text.Json.Serialization;

namespace Rubidum;

public enum MacroMode
{
    Once,
    Repeat,
    WhileHeld,
    Toggle,
}

public sealed class Macro
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = "Новый макрос";

    public MacroMode Mode { get; set; }

    /// <summary>For <see cref="MacroMode.Repeat"/>.</summary>
    public int Times { get; set; } = 2;

    /// <summary>Between two rounds, ms.</summary>
    public int Pause { get; set; } = 50;

    public List<MacroStep> Steps { get; set; } = [];
}

public enum Stroke
{
    Tap,
    Down,
    Up,
}

public enum MouseButton
{
    Left,
    Right,
    Middle,
    Back,
    Forward,
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(KeyStep), "key")]
[JsonDerivedType(typeof(MouseStep), "mouse")]
[JsonDerivedType(typeof(WheelStep), "wheel")]
[JsonDerivedType(typeof(DelayStep), "delay")]
[JsonDerivedType(typeof(TextStep), "text")]
public abstract record MacroStep;

/// <param name="Hold">For a tap: how long the key stays down, ms.</param>
public sealed record KeyStep(byte Code, Stroke Stroke = Stroke.Tap, int Hold = 20) : MacroStep;

public sealed record MouseStep(MouseButton Button, Stroke Stroke = Stroke.Tap, int Hold = 20) : MacroStep;

/// <param name="Clicks">Positive: away from the user.</param>
public sealed record WheelStep(int Clicks) : MacroStep;

public sealed record DelayStep(int Ms) : MacroStep;

public sealed record TextStep(string Text) : MacroStep;

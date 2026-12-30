using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Rubidum.Ui;

/// <summary>One key of the drawing.</summary>
internal sealed class KeyCap : Button
{
    public static readonly DependencyProperty LegendProperty = Property<string>(nameof(Legend), "");
    public static readonly DependencyProperty CornerProperty = Property<string>(nameof(Corner), "");
    public static readonly DependencyProperty IsChangedProperty = Property(nameof(IsChanged), false);
    public static readonly DependencyProperty IsInheritedProperty = Property(nameof(IsInherited), false);
    public static readonly DependencyProperty IsSelectedProperty = Property(nameof(IsSelected), false);
    public static readonly DependencyProperty IsHeldProperty = Property(nameof(IsHeld), false);
    public static readonly DependencyProperty IsPassedProperty = Property(nameof(IsPassed), false);

    public KeyCap(PhysicalKey place)
    {
        Place = place;
        SetResourceReference(StyleProperty, typeof(KeyCap));
    }

    public PhysicalKey Place { get; }

    public string Legend
    {
        get => (string)GetValue(LegendProperty);
        set => SetValue(LegendProperty, value);
    }

    /// <summary>What a changed key was before.</summary>
    public string Corner
    {
        get => (string)GetValue(CornerProperty);
        set => SetValue(CornerProperty, value);
    }

    public bool IsChanged
    {
        get => (bool)GetValue(IsChangedProperty);
        set => SetValue(IsChangedProperty, value);
    }

    /// <summary>On the Fn layer: does what it does without Fn.</summary>
    public bool IsInherited
    {
        get => (bool)GetValue(IsInheritedProperty);
        set => SetValue(IsInheritedProperty, value);
    }

    public bool IsSelected
    {
        get => (bool)GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty, value);
    }

    /// <summary>Down on the real keyboard right now.</summary>
    public bool IsHeld
    {
        get => (bool)GetValue(IsHeldProperty);
        set => SetValue(IsHeldProperty, value);
    }

    /// <summary>Its switch has been checked and is fine.</summary>
    public bool IsPassed
    {
        get => (bool)GetValue(IsPassedProperty);
        set => SetValue(IsPassedProperty, value);
    }

    public void Describe(string name) => AutomationProperties.SetName(this, name);

    private static DependencyProperty Property<T>(string name, T initial) =>
        DependencyProperty.Register(name, typeof(T), typeof(KeyCap), new PropertyMetadata(initial));
}

/// <summary>Draws a keyboard from its model, as large as fits.</summary>
internal sealed class KeyboardView : Panel
{
    private const double LargestKey = 80;
    private KeyboardModel? _model;

    public event Action<string>? KeyClicked;

    public IReadOnlyDictionary<string, KeyCap> Caps { get; private set; } = new Dictionary<string, KeyCap>();

    public void Build(KeyboardModel model)
    {
        _model = model;
        var places = model.Keys.ToList();
        if (model.Knob is { } knob)
        {
            var third = knob.Width / 3;
            places.Add(knob with { Id = KeyboardModel.KnobLeft, Width = third });
            places.Add(knob with { X = knob.X + third, Width = third });
            places.Add(knob with { Id = KeyboardModel.KnobRight, X = knob.X + 2 * third, Width = third });
        }
        Caps = places.ToDictionary(p => p.Id, p => new KeyCap(p));
        Children.Clear();
        foreach (var cap in Caps.Values)
        {
            cap.Click += (_, _) => KeyClicked?.Invoke(cap.Place.Id);
            Children.Add(cap);
        }
    }

    protected override Size MeasureOverride(Size available)
    {
        if (_model is null)
        {
            return default;
        }
        var unit = Unit(available);
        foreach (KeyCap cap in Children)
        {
            var word = cap.Legend.Split(' ', '+', '-').Max(w => w.Length);
            var fits = (cap.Place.Width * unit - 10) / (word * 0.61);
            cap.FontSize = Math.Max(8, Math.Min(fits, unit * (cap.Legend.Length == 1 ? 0.24 : cap.Legend.Length <= 5 && cap.Place.Width >= 1 ? 0.19 : 0.165)));
            cap.Measure(new Size(cap.Place.Width * unit, unit));
        }
        return new Size(_model.Width * unit, _model.Height * unit);
    }

    protected override Size ArrangeOverride(Size size)
    {
        if (_model is not null)
        {
            var unit = Unit(size);
            foreach (KeyCap cap in Children)
            {
                cap.Arrange(new Rect(cap.Place.X * unit, cap.Place.Y * unit, cap.Place.Width * unit, unit));
            }
        }
        return size;
    }

    private double Unit(Size size) => Math.Min(LargestKey, Math.Min(size.Width / _model!.Width, size.Height / _model.Height));
}

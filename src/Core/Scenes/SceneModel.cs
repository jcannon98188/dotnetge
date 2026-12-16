using System;
using System.Collections.Generic;
using System.Globalization;
using DotNetGE.Ecs;

namespace DotNetGE.Scenes;

/// <summary>The Component types a game defines, looked up by their full C# name or their stable id (ADR 0023: a Scene is baked after the C# compile, against the descriptors that exist then). The engine's own authored Components (the parent link, the Scene root, the local Transform and the interpolation Tag) are always included.</summary>
[UnstableApi]
public sealed class ComponentCatalog
{
    private readonly List<ComponentDescriptor> _all = [];
    private readonly Dictionary<string, ComponentDescriptor> _byName = new(StringComparer.Ordinal);
    private readonly Dictionary<ulong, ComponentDescriptor> _byId = [];

    /// <summary>Creates a catalog of <paramref name="descriptors"/> (for generated Components, <c>GeneratedComponents.All</c>). The engine's own Scene Components are always included.</summary>
    /// <exception cref="ArgumentException">Two descriptors share a name or a stable id.</exception>
    public ComponentCatalog(IEnumerable<ComponentDescriptor> descriptors)
    {
        ArgumentNullException.ThrowIfNull(descriptors);
        Add(ParentLink.Descriptor);
        Add(SceneRoot.Descriptor);
        Add(DotNetGE.Transforms.LocalTransform.Descriptor);
        Add(DotNetGE.Transforms.Interpolated.Descriptor);
        foreach (var descriptor in descriptors)
        {
            if (_byId.TryGetValue(descriptor.StableId, out var existing) && ReferenceEquals(existing, descriptor))
            {
                continue;
            }

            Add(descriptor);
        }
    }

    /// <summary>Every descriptor in the catalog, in the order they were added.</summary>
    public IReadOnlyList<ComponentDescriptor> All => _all;

    /// <summary>Finds a Component by its full C# name, such as <c>Game.Position</c>.</summary>
    public bool TryGetByName(string name, out ComponentDescriptor descriptor) => _byName.TryGetValue(name, out descriptor!);

    /// <summary>Finds a Component by its stable id.</summary>
    public bool TryGetById(ulong stableId, out ComponentDescriptor descriptor) => _byId.TryGetValue(stableId, out descriptor!);

    private void Add(ComponentDescriptor descriptor)
    {
        if (_byId.ContainsKey(descriptor.StableId) || _byName.ContainsKey(descriptor.Name))
        {
            throw new ArgumentException($"The Component {descriptor.Name} (stable id {descriptor.StableId:X16}) is already in the catalog.", nameof(descriptor));
        }

        _all.Add(descriptor);
        _byName.Add(descriptor.Name, descriptor);
        _byId.Add(descriptor.StableId, descriptor);
    }
}

/// <summary>What a <see cref="SceneValue"/> holds.</summary>
[UnstableApi]
public enum SceneValueKind
{
    /// <summary>No value: a null Entity, Asset Reference or text.</summary>
    Null,

    /// <summary>A boolean.</summary>
    Bool,

    /// <summary>A whole number that fits a signed 64-bit integer.</summary>
    Integer,

    /// <summary>A whole number above the signed 64-bit range.</summary>
    Unsigned,

    /// <summary>A number with a fraction or exponent.</summary>
    Float,

    /// <summary>A string: a literal text, an Asset path, or the local name of an Entity.</summary>
    String,

    /// <summary>A live Entity handle, accepted in Spawn overrides only.</summary>
    Entity,
}

/// <summary>A field value as authored in a Scene, in a Spawn override or in a builder: the same value whether it came from text or from C#.</summary>
[UnstableApi]
public readonly struct SceneValue : IEquatable<SceneValue>
{
    private readonly string? _text;
    private readonly long _integer;
    private readonly double _float;

    private SceneValue(SceneValueKind kind, string? text, long integer, double number)
    {
        Kind = kind;
        _text = text;
        _integer = integer;
        _float = number;
    }

    /// <summary>What the value holds.</summary>
    public SceneValueKind Kind { get; }

    /// <summary>The value of a <see cref="SceneValueKind.String"/>.</summary>
    public string Text => _text ?? string.Empty;

    /// <summary>The value of a <see cref="SceneValueKind.Bool"/>.</summary>
    public bool Bool => _integer != 0;

    /// <summary>The value of an <see cref="SceneValueKind.Integer"/>; for <see cref="SceneValueKind.Unsigned"/> and <see cref="SceneValueKind.Entity"/> the same 64 bits.</summary>
    public long Integer => _integer;

    /// <summary>The value of a <see cref="SceneValueKind.Float"/>, or an integer as a double.</summary>
    public double Float => Kind == SceneValueKind.Float ? _float : Kind == SceneValueKind.Unsigned ? (double)(ulong)_integer : _integer;

    /// <summary>The null value.</summary>
    public static SceneValue Null => default;

    /// <summary>A boolean.</summary>
    public static SceneValue Of(bool value) => new(SceneValueKind.Bool, null, value ? 1 : 0, 0);

    /// <summary>A whole number.</summary>
    public static SceneValue Of(long value) => new(SceneValueKind.Integer, null, value, 0);

    /// <summary>A whole number above the signed range.</summary>
    public static SceneValue Of(ulong value) => value <= long.MaxValue ? new(SceneValueKind.Integer, null, (long)value, 0) : new(SceneValueKind.Unsigned, null, unchecked((long)value), 0);

    /// <summary>A number with a fraction.</summary>
    public static SceneValue Of(double value) => new(SceneValueKind.Float, null, 0, value);

    /// <summary>A string; null is the null value.</summary>
    public static SceneValue Of(string? value) => value is null ? default : new(SceneValueKind.String, value, 0, 0);

    /// <summary>A live Entity handle, for the overrides of a Spawn.</summary>
    public static SceneValue Of(Entity value) => new(SceneValueKind.Entity, null, unchecked((long)value.Value), 0);

    /// <summary>A boolean.</summary>
    public static implicit operator SceneValue(bool value) => Of(value);

    /// <summary>A whole number.</summary>
    public static implicit operator SceneValue(int value) => Of((long)value);

    /// <summary>A whole number.</summary>
    public static implicit operator SceneValue(long value) => Of(value);

    /// <summary>A whole number.</summary>
    public static implicit operator SceneValue(ulong value) => Of(value);

    /// <summary>A number.</summary>
    public static implicit operator SceneValue(float value) => Of((double)value);

    /// <summary>A number.</summary>
    public static implicit operator SceneValue(double value) => Of(value);

    /// <summary>A string.</summary>
    public static implicit operator SceneValue(string? value) => Of(value);

    /// <summary>An Entity handle.</summary>
    public static implicit operator SceneValue(Entity value) => Of(value);

    /// <inheritdoc />
    public bool Equals(SceneValue other) => Kind == other.Kind && _text == other._text && _integer == other._integer && _float.Equals(other._float);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is SceneValue other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Kind, _text, _integer, _float);

    /// <inheritdoc />
    public override string ToString() => Kind switch
    {
        SceneValueKind.Null => "null",
        SceneValueKind.Bool => Bool ? "true" : "false",
        SceneValueKind.Integer => _integer.ToString(CultureInfo.InvariantCulture),
        SceneValueKind.Unsigned => ((ulong)_integer).ToString(CultureInfo.InvariantCulture),
        SceneValueKind.Float => _float.ToString("R", CultureInfo.InvariantCulture),
        SceneValueKind.Entity => "Entity(" + ((ulong)_integer).ToString(CultureInfo.InvariantCulture) + ")",
        _ => "\"" + Text + "\"",
    };

    /// <summary>Equality.</summary>
    public static bool operator ==(SceneValue left, SceneValue right) => left.Equals(right);

    /// <summary>Inequality.</summary>
    public static bool operator !=(SceneValue left, SceneValue right) => !left.Equals(right);
}

/// <summary>One Component on an authored Entity: its full C# type name and the fields it sets, by dotted path (a nested struct field is <c>Heading.Title</c>). A field not listed is zero.</summary>
[UnstableApi]
public sealed class SceneComponent
{
    /// <summary>Creates a Component entry.</summary>
    public SceneComponent(string type)
    {
        ArgumentException.ThrowIfNullOrEmpty(type);
        Type = type;
    }

    /// <summary>The full C# name of the Component type, such as <c>Game.Position</c>.</summary>
    public string Type { get; }

    /// <summary>The fields that are set, in the order they were written.</summary>
    public List<KeyValuePair<string, SceneValue>> Fields { get; } = [];
}

/// <summary>A value override of a nested Scene's instance, or of a Spawn: entity path, Component and field (ADR 0023). It cannot add or remove Entities or Components.</summary>
[UnstableApi]
public readonly struct SceneOverride : IEquatable<SceneOverride>
{
    /// <summary>Creates an override.</summary>
    /// <param name="entity">The local name of the Entity inside the Scene, with <c>/</c> between the names of nested instances and the Entity (<c>torch/flame</c>).</param>
    /// <param name="component">The full C# name of the Component type.</param>
    /// <param name="field">The dotted field path.</param>
    /// <param name="value">The new value.</param>
    public SceneOverride(string entity, string component, string field, SceneValue value)
    {
        Entity = entity ?? throw new ArgumentNullException(nameof(entity));
        Component = component ?? throw new ArgumentNullException(nameof(component));
        Field = field ?? throw new ArgumentNullException(nameof(field));
        Value = value;
    }

    /// <summary>The path of the Entity.</summary>
    public string Entity { get; }

    /// <summary>The Component type.</summary>
    public string Component { get; }

    /// <summary>The field path.</summary>
    public string Field { get; }

    /// <summary>The value.</summary>
    public SceneValue Value { get; }

    /// <inheritdoc />
    public bool Equals(SceneOverride other) => Entity == other.Entity && Component == other.Component && Field == other.Field && Value == other.Value;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is SceneOverride other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Entity, Component, Field, Value);

    /// <inheritdoc />
    public override string ToString() => Entity + "." + Component + "." + Field + " = " + Value;

    /// <summary>Equality.</summary>
    public static bool operator ==(SceneOverride left, SceneOverride right) => left.Equals(right);

    /// <summary>Inequality.</summary>
    public static bool operator !=(SceneOverride left, SceneOverride right) => !left.Equals(right);
}

/// <summary>One node of a Scene: an Entity with Components, or a nested Scene's instance.</summary>
[UnstableApi]
public sealed class SceneNode
{
    /// <summary>The local name, unique within the Scene, used by overrides, by Entity-typed fields and for lookup at spawn; it is not a runtime Component. Null for an unnamed node.</summary>
    public string? Name { get; set; }

    /// <summary>The local name of the parent node, or null for a root.</summary>
    public string? Parent { get; set; }

    /// <summary>For a nested Scene, the path of the Scene Asset it instances; null for an Entity.</summary>
    public string? Scene { get; set; }

    /// <summary>The Components of an Entity node.</summary>
    public List<SceneComponent> Components { get; } = [];

    /// <summary>The value overrides of a nested Scene node.</summary>
    public List<SceneOverride> Overrides { get; } = [];
}

/// <summary>
/// The plain C# model of a Scene (ADR 0023): the value the text syntax reads and writes and a builder produces, so the C# path and the text path give the same Scene.
/// It names Components and Assets and holds no layout, which is why it must be baked against the compiled Components before it spawns.
/// </summary>
[UnstableApi]
public sealed class SceneDocument
{
    /// <summary>The nodes in authoring order.</summary>
    public List<SceneNode> Nodes { get; } = [];
}

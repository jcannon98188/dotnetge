using System;
using System.Collections.Generic;

namespace DotNetGE.Input;

/// <summary>What an Action's value is (ADR 0031): a button, a one-dimensional axis or a two-dimensional axis.</summary>
[UnstableApi]
public enum ActionKind
{
    /// <summary>Held, pressed, released and for how many Fixed Updates it has been held.</summary>
    Button = 0,

    /// <summary>One number, normally between -1 and 1.</summary>
    Axis1D = 1,

    /// <summary>Two numbers, normally of length up to 1.</summary>
    Axis2D = 2,
}

/// <summary>
/// Declares an Action Map on a partial static class. The source generator in <c>DotNetGE.Core.Generators</c> emits, in that class, one typed handle per
/// Action declared by <see cref="ButtonActionAttribute"/>, <see cref="Axis1DActionAttribute"/> and <see cref="Axis2DActionAttribute"/> beside it, and
/// <c>&lt;AssemblyName&gt;.GeneratedActions.All</c> listing every declared Action (ADR 0031).
/// </summary>
[UnstableApi]
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class ActionMapAttribute : Attribute
{
    /// <summary>Declares the Action Map called <paramref name="name"/>.</summary>
    public ActionMapAttribute(string name)
    {
        Name = name;
    }

    /// <summary>The Action Map's name, unique in the assembly.</summary>
    public string Name { get; }
}

/// <summary>Declares a button Action in the Action Map of the class it is placed on.</summary>
[UnstableApi]
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class ButtonActionAttribute : Attribute
{
    /// <summary>Declares the button Action <paramref name="name"/>, which must be a C# identifier.</summary>
    public ButtonActionAttribute(string name)
    {
        Name = name;
    }

    /// <summary>The Action's name, unique in its Action Map.</summary>
    public string Name { get; }
}

/// <summary>Declares a one-dimensional axis Action in the Action Map of the class it is placed on.</summary>
[UnstableApi]
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class Axis1DActionAttribute : Attribute
{
    /// <summary>Declares the axis Action <paramref name="name"/>, which must be a C# identifier.</summary>
    public Axis1DActionAttribute(string name)
    {
        Name = name;
    }

    /// <summary>The Action's name, unique in its Action Map.</summary>
    public string Name { get; }
}

/// <summary>Declares a two-dimensional axis Action in the Action Map of the class it is placed on.</summary>
[UnstableApi]
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class Axis2DActionAttribute : Attribute
{
    /// <summary>Declares the axis Action <paramref name="name"/>, which must be a C# identifier.</summary>
    public Axis2DActionAttribute(string name)
    {
        Name = name;
    }

    /// <summary>The Action's name, unique in its Action Map.</summary>
    public string Name { get; }
}

/// <summary>The generated, reflection-free description of one Action: its Action Map, name, kind and index in the catalog (ADR 0031).</summary>
[UnstableApi]
public sealed class ActionDescriptor
{
    /// <summary>Creates a descriptor. Called by generated code and by tests that declare Actions by hand.</summary>
    /// <param name="map">The Action Map's name.</param>
    /// <param name="name">The Action's name.</param>
    /// <param name="kind">What the Action's value is.</param>
    /// <param name="index">The index of the Action in the catalog's list; handles carry it.</param>
    public ActionDescriptor(string map, string name, ActionKind kind, int index)
    {
        ArgumentException.ThrowIfNullOrEmpty(map);
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        Map = map;
        Name = name;
        Kind = kind;
        Index = index;
    }

    /// <summary>The Action Map's name.</summary>
    public string Map { get; }

    /// <summary>The Action's name, unique in its Action Map.</summary>
    public string Name { get; }

    /// <summary>What the Action's value is.</summary>
    public ActionKind Kind { get; }

    /// <summary>The index of the Action in the catalog; the typed handles carry it.</summary>
    public int Index { get; }

    /// <summary>The name a Binding file and a Binding Overrides document use: the Action Map, a dot and the Action.</summary>
    public string FullName => Map + "." + Name;

    /// <inheritdoc />
    public override string ToString() => FullName;
}

/// <summary>A typed handle to a button Action, emitted by the source generator. It is only an index: no strings at run time.</summary>
[UnstableApi]
public readonly struct ButtonAction : IEquatable<ButtonAction>
{
    /// <summary>Creates a handle to the Action at <paramref name="index"/> in the catalog.</summary>
    public ButtonAction(int index)
    {
        Index = index;
    }

    /// <summary>The Action's index in the catalog.</summary>
    public int Index { get; }

    /// <inheritdoc />
    public bool Equals(ButtonAction other) => Index == other.Index;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ButtonAction other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => Index;

    /// <summary>True when both handles name the same Action.</summary>
    public static bool operator ==(ButtonAction left, ButtonAction right) => left.Equals(right);

    /// <summary>True when the handles name different Actions.</summary>
    public static bool operator !=(ButtonAction left, ButtonAction right) => !left.Equals(right);
}

/// <summary>A typed handle to a one-dimensional axis Action, emitted by the source generator.</summary>
[UnstableApi]
public readonly struct Axis1DAction : IEquatable<Axis1DAction>
{
    /// <summary>Creates a handle to the Action at <paramref name="index"/> in the catalog.</summary>
    public Axis1DAction(int index)
    {
        Index = index;
    }

    /// <summary>The Action's index in the catalog.</summary>
    public int Index { get; }

    /// <inheritdoc />
    public bool Equals(Axis1DAction other) => Index == other.Index;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Axis1DAction other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => Index;

    /// <summary>True when both handles name the same Action.</summary>
    public static bool operator ==(Axis1DAction left, Axis1DAction right) => left.Equals(right);

    /// <summary>True when the handles name different Actions.</summary>
    public static bool operator !=(Axis1DAction left, Axis1DAction right) => !left.Equals(right);
}

/// <summary>A typed handle to a two-dimensional axis Action, emitted by the source generator.</summary>
[UnstableApi]
public readonly struct Axis2DAction : IEquatable<Axis2DAction>
{
    /// <summary>Creates a handle to the Action at <paramref name="index"/> in the catalog.</summary>
    public Axis2DAction(int index)
    {
        Index = index;
    }

    /// <summary>The Action's index in the catalog.</summary>
    public int Index { get; }

    /// <inheritdoc />
    public bool Equals(Axis2DAction other) => Index == other.Index;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Axis2DAction other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => Index;

    /// <summary>True when both handles name the same Action.</summary>
    public static bool operator ==(Axis2DAction left, Axis2DAction right) => left.Equals(right);

    /// <summary>True when the handles name different Actions.</summary>
    public static bool operator !=(Axis2DAction left, Axis2DAction right) => !left.Equals(right);
}

/// <summary>
/// The Actions a Game declares, as one validated list: what <c>GeneratedActions.All</c> holds, checked for unique names and consecutive indices. The
/// Input Service evaluates Bindings against it and a World registers it to get an Action State (ADR 0031).
/// </summary>
[UnstableApi]
public sealed class ActionCatalog
{
    private readonly ActionDescriptor[] _actions;
    private readonly string[] _maps;
    private readonly Dictionary<string, ActionDescriptor> _byFullName = new(StringComparer.Ordinal);

    /// <summary>Creates a catalog from <paramref name="actions"/>, whose indices must be 0, 1, 2 and so on in list order.</summary>
    /// <exception cref="ArgumentException">An index is out of place or two Actions share a full name.</exception>
    public ActionCatalog(IEnumerable<ActionDescriptor> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);
        _actions = [.. actions];
        var maps = new List<string>();
        for (var i = 0; i < _actions.Length; i++)
        {
            var action = _actions[i];
            if (action.Index != i)
            {
                throw new ArgumentException($"The Action {action.FullName} has index {action.Index} but stands at position {i}: indices must be consecutive in list order.", nameof(actions));
            }

            if (!_byFullName.TryAdd(action.FullName, action))
            {
                throw new ArgumentException($"The Action {action.FullName} is declared twice.", nameof(actions));
            }

            if (!maps.Exists(map => string.Equals(map, action.Map, StringComparison.Ordinal)))
            {
                maps.Add(action.Map);
            }
        }

        _maps = [.. maps];
    }

    /// <summary>Every Action, in index order.</summary>
    public IReadOnlyList<ActionDescriptor> Actions => _actions;

    /// <summary>The names of the Action Maps, in the order their first Action appears.</summary>
    public IReadOnlyList<string> Maps => _maps;

    /// <summary>The number of Actions.</summary>
    public int Count => _actions.Length;

    /// <summary>The Action with the full name <paramref name="fullName"/> (<c>Map.Action</c>), or null.</summary>
    public ActionDescriptor? Find(string fullName) => _byFullName.TryGetValue(fullName, out var found) ? found : null;

    /// <summary>The index of the Action Map called <paramref name="map"/> in <see cref="Maps"/>, or -1.</summary>
    public int IndexOfMap(string map)
    {
        for (var i = 0; i < _maps.Length; i++)
        {
            if (string.Equals(_maps[i], map, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }
}

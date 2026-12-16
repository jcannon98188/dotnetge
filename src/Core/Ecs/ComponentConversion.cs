using System;
using System.Runtime.InteropServices;

namespace DotNetGE.Ecs;

/// <summary>
/// Marks a static method of a Game Module as the authored converter of one Component whose layout changed (ADR 0004). When the dev launcher reloads the module with a
/// Snapshot of the old World, each value of the Component is first rebuilt by the built-in diff (fields that kept their name and kind are copied, a field that was only
/// renamed is followed when that is unambiguous, everything else starts zeroed); the converter then runs on every value to fill in what the diff could not know.
/// The method must be <c>public static void</c> or <c>internal static void</c> and take one <see cref="ComponentConversion"/> by <c>in</c>. It runs only when the layout changed
/// (or, with <see cref="From"/>, when the old Component had another name), so a Reload that changed nothing about the Component never converts it.
/// </summary>
[UnstableApi]
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class ComponentConverterAttribute : Attribute
{
    /// <summary>Marks the converter of the Component <paramref name="component"/>.</summary>
    /// <param name="component">The full C# name of the Component in the new module, as in <see cref="ComponentDescriptor.Name"/> (for example <c>Game.Health</c>).</param>
    public ComponentConverterAttribute(string component)
    {
        ArgumentException.ThrowIfNullOrEmpty(component);
        Component = component;
    }

    /// <summary>The full C# name of the Component in the new module.</summary>
    public string Component { get; }

    /// <summary>The full C# name the Component had in the old module, when the type was renamed or moved (a Component's identity is the hash of its full name); null means the same name.</summary>
    public string? From { get; init; }
}

/// <summary>
/// One value of a Component being rebuilt for a new layout (ADR 0004), handed to a <see cref="ComponentConverterAttribute"/> method. <see cref="NewBytes"/> already holds what the
/// built-in diff produced; the converter reads fields of the old value by name and writes fields of the new one by name. It is valid only during the call.
/// </summary>
[UnstableApi]
public readonly ref struct ComponentConversion
{
    private readonly ReadOnlySpan<byte> _old;
    private readonly Span<byte> _new;

    internal ComponentConversion(ComponentDescriptor from, ReadOnlySpan<byte> oldValue, ComponentDescriptor to, Span<byte> newValue)
    {
        From = from;
        To = to;
        _old = oldValue;
        _new = newValue;
    }

    /// <summary>The Component as the old module described it.</summary>
    public ComponentDescriptor From { get; }

    /// <summary>The Component as the new module describes it.</summary>
    public ComponentDescriptor To { get; }

    /// <summary>The bytes of the old value, in the old layout.</summary>
    public ReadOnlySpan<byte> OldBytes => _old;

    /// <summary>The bytes of the new value, in the new layout. Writing here changes the converted value.</summary>
    public Span<byte> NewBytes => _new;

    /// <summary>True when the old Component had a settable field called <paramref name="field"/> (a dotted path such as <c>Heading.Title</c>).</summary>
    public bool OldHas(string field) => From.TryGetField(field, out _);

    /// <summary>Reads the old field <paramref name="field"/> as a <typeparamref name="T"/> of the field's size.</summary>
    /// <exception cref="ArgumentException">The old Component has no such field, or <typeparamref name="T"/> is not the size of the field.</exception>
    public T ReadOld<T>(string field)
        where T : unmanaged
    {
        var found = Find(From, field, "old");
        CheckSize<T>(found, field);
        return MemoryMarshal.Read<T>(_old.Slice(found.Offset, found.Size));
    }

    /// <summary>Writes the new field <paramref name="field"/> as a <typeparamref name="T"/> of the field's size.</summary>
    /// <exception cref="ArgumentException">The new Component has no such field, or <typeparamref name="T"/> is not the size of the field.</exception>
    public void WriteNew<T>(string field, T value)
        where T : unmanaged
    {
        var found = Find(To, field, "new");
        CheckSize<T>(found, field);
        MemoryMarshal.Write(_new.Slice(found.Offset, found.Size), in value);
    }

    private static ComponentField Find(ComponentDescriptor descriptor, string field, string side)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (!descriptor.TryGetField(field, out var found))
        {
            throw new ArgumentException($"The {side} Component {descriptor.Name} has no settable field {field}.", nameof(field));
        }

        return found;
    }

    private static unsafe void CheckSize<T>(ComponentField found, string field)
        where T : unmanaged
    {
        if (sizeof(T) != found.Size)
        {
            throw new ArgumentException($"Field {field} is {found.Size} bytes and the type asked for is {sizeof(T)}.", nameof(field));
        }
    }
}

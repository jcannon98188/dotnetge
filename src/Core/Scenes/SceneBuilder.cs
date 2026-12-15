using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DotNetGE.Ecs;

namespace DotNetGE.Scenes;

/// <summary>
/// Builds a <see cref="SceneDocument"/> in C# (ADR 0023). It makes the same document the text syntax reads, so a Scene made here bakes to the same bytes as the same Scene written as text.
/// Components are added as typed values and their set fields are read through the generated descriptor; a field that is zero is left out, as in the text.
/// </summary>
[UnstableApi]
public sealed class SceneBuilder
{
    /// <summary>The Scene made so far.</summary>
    public SceneDocument Document { get; } = new();

    /// <summary>Adds an Entity node.</summary>
    /// <param name="name">The local name used by parents, overrides and Entity fields; null for an Entity nothing refers to.</param>
    /// <param name="parent">The local name of the parent node; null for a root.</param>
    public SceneEntityBuilder Entity(string? name = null, string? parent = null)
    {
        var node = new SceneNode { Name = name, Parent = parent };
        Document.Nodes.Add(node);
        return new SceneEntityBuilder(node);
    }

    /// <summary>Adds an instance of another Scene Asset.</summary>
    /// <param name="scene">The nested Scene Asset's path.</param>
    /// <param name="name">The local name of the instance.</param>
    /// <param name="parent">The local name of the parent node; null for a root.</param>
    /// <param name="overrides">Values to change inside the nested Scene.</param>
    public SceneBuilder Nested(string scene, string? name = null, string? parent = null, params SceneOverride[] overrides)
    {
        ArgumentException.ThrowIfNullOrEmpty(scene);
        var node = new SceneNode { Name = name, Parent = parent, Scene = scene };
        node.Overrides.AddRange(overrides);
        Document.Nodes.Add(node);
        return this;
    }

    /// <summary>The Scene as canonical text (see <see cref="SceneText.Write"/>).</summary>
    public string ToText() => SceneText.Write(Document);
}

/// <summary>Adds Components to one Entity node of a <see cref="SceneBuilder"/>.</summary>
[UnstableApi]
public sealed class SceneEntityBuilder
{
    private readonly SceneNode _node;

    internal SceneEntityBuilder(SceneNode node)
    {
        _node = node;
    }

    /// <summary>Adds <typeparamref name="T"/> with <paramref name="value"/>. Entity and text fields must be unset: they refer to a World, and a Scene names an Entity or a text through <see cref="Set"/>.</summary>
    /// <exception cref="ArgumentException">An Entity or text field is set.</exception>
    public SceneEntityBuilder Add<T>(in T value)
        where T : unmanaged, IComponent
    {
        var descriptor = T.Descriptor;
        var component = new SceneComponent(descriptor.Name);
        var bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in value), 1));
        foreach (var field in descriptor.Fields)
        {
            var bits = SceneValues.ReadBits(bytes[field.Offset..], field.Size);
            if (bits == 0)
            {
                continue;
            }

            component.Fields.Add(new KeyValuePair<string, SceneValue>(field.Name, ToValue(descriptor, field, bits)));
        }

        _node.Components.Add(component);
        return this;
    }

    /// <summary>Adds Tag or Component <typeparamref name="T"/> with every field zero.</summary>
    public SceneEntityBuilder Add<T>()
        where T : unmanaged, IComponent
    {
        _node.Components.Add(new SceneComponent(T.Descriptor.Name));
        return this;
    }

    /// <summary>Sets one field of a Component by name, adding the Component when the Entity does not list it yet. Use it for what a typed value cannot hold: an Entity by name, a text, an Asset by path.</summary>
    /// <param name="component">The full C# name of the Component type.</param>
    /// <param name="field">The dotted field path.</param>
    /// <param name="value">The value.</param>
    public SceneEntityBuilder Set(string component, string field, SceneValue value)
    {
        ArgumentException.ThrowIfNullOrEmpty(component);
        ArgumentException.ThrowIfNullOrEmpty(field);
        var entry = _node.Components.Find(c => string.Equals(c.Type, component, StringComparison.Ordinal));
        if (entry is null)
        {
            entry = new SceneComponent(component);
            _node.Components.Add(entry);
        }

        entry.Fields.Add(new KeyValuePair<string, SceneValue>(field, value));
        return this;
    }

    private static SceneValue ToValue(ComponentDescriptor descriptor, ComponentField field, ulong bits)
    {
        switch (field.Kind)
        {
            case ComponentFieldKind.Bool:
                return SceneValue.Of(true);
            case ComponentFieldKind.Int8:
                return SceneValue.Of((long)(sbyte)bits);
            case ComponentFieldKind.Int16:
                return SceneValue.Of((long)(short)bits);
            case ComponentFieldKind.Int32:
                return SceneValue.Of((long)(int)bits);
            case ComponentFieldKind.Int64:
                return SceneValue.Of((long)bits);
            case ComponentFieldKind.UInt8:
            case ComponentFieldKind.UInt16:
            case ComponentFieldKind.UInt32:
            case ComponentFieldKind.UInt64:
            case ComponentFieldKind.AssetRef:
                return SceneValue.Of(bits);
            case ComponentFieldKind.Single:
                return SceneValue.Of((double)BitConverter.UInt32BitsToSingle((uint)bits));
            case ComponentFieldKind.Double:
                return SceneValue.Of(BitConverter.UInt64BitsToDouble(bits));
            default:
                throw new ArgumentException($"{descriptor.Name}.{field.Name} holds an Entity or a text, which belongs to a World; leave it unset and use Set to name an Entity or give a text.");
        }
    }
}

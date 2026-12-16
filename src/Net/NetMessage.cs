using System;
using DotNetGE.Ecs;

namespace DotNetGE.Net;

/// <summary>
/// Marks a <c>partial struct</c> as a network message (ADR 0005): plain unmanaged data that is sent between a Server and a Client on a Channel instead of being part of replicated state.
/// The source generator in <c>DotNetGE.Core.Generators</c> adds the <see cref="INetMessage"/> implementation and the <see cref="NetMessageDescriptor"/>; the Transport carries
/// the fields it lists, never the raw bytes of the struct. An <see cref="Entity"/> field is sent as the Entity's <see cref="NetworkId"/> and arrives as the receiver's Entity for it.
/// A message may not hold a <see cref="TextHandle"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
public sealed class NetMessageAttribute : Attribute
{
}

/// <summary>Implemented by generated code for every <see cref="NetMessageAttribute"/> struct; not meant to be implemented by hand.</summary>
public interface INetMessage
{
    /// <summary>The generated descriptor of this message type. It is one shared instance per type.</summary>
    static abstract NetMessageDescriptor Descriptor { get; }
}

/// <summary>The generated, reflection-free description of one network message type: a stable 64-bit identity, its size and the fields that travel.</summary>
public sealed class NetMessageDescriptor
{
    private readonly ComponentField[] _fields;

    /// <summary>Creates a descriptor. Called by generated code.</summary>
    /// <param name="stableId">A 64-bit FNV-1a hash of <paramref name="name"/> computed at build time.</param>
    /// <param name="name">The full C# name of the type without <c>global::</c>.</param>
    /// <param name="size">The size in bytes of one value, at least 1.</param>
    /// <param name="fields">The fields that travel, nested structs followed, with the offsets of the running layout.</param>
    public NetMessageDescriptor(ulong stableId, string name, int size, ComponentField[] fields)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);
        ArgumentNullException.ThrowIfNull(fields);
        var hash = 14695981039346656037UL;
        hash = Mix(hash, (ulong)size);
        foreach (var field in fields)
        {
            if (field.Offset < 0 || field.Size < 0 || field.Offset + field.Size > size)
            {
                throw new ArgumentOutOfRangeException(nameof(fields), $"The field {field.Name} does not fit in a message of {size} bytes.");
            }

            if (field.Kind == ComponentFieldKind.TextHandle)
            {
                throw new ArgumentException($"The field {field.Name} is a TextHandle: a handle belongs to one World and a message does not carry one.", nameof(fields));
            }

            foreach (var c in field.Name)
            {
                hash = Mix(hash, c);
            }

            hash = Mix(hash, (ulong)field.Offset);
            hash = Mix(hash, (ulong)field.Size);
            hash = Mix(hash, (ulong)field.Kind);
        }

        StableId = stableId;
        Name = name;
        Size = size;
        LayoutHash = hash;
        _fields = (ComponentField[])fields.Clone();
    }

    /// <summary>A 64-bit hash of <see cref="Name"/> that does not change between builds, platforms or runs.</summary>
    public ulong StableId { get; }

    /// <summary>The full C# name of the type without <c>global::</c>.</summary>
    public string Name { get; }

    /// <summary>The size in bytes of one value.</summary>
    public int Size { get; }

    /// <summary>A 64-bit hash of the size and of every field's path, offset, size and kind; the handshake compares it so two builds with different message layouts do not talk.</summary>
    public ulong LayoutHash { get; }

    /// <summary>The fields that travel, in declaration order.</summary>
    public ReadOnlySpan<ComponentField> Fields => _fields;

    /// <inheritdoc />
    public override string ToString() => Name;

    private static ulong Mix(ulong hash, ulong value)
    {
        for (var i = 0; i < 8; i++)
        {
            hash = (hash ^ ((value >> (8 * i)) & 0xFF)) * 1099511628211UL;
        }

        return hash;
    }
}

/// <summary>A message that arrived, with who sent it and the tick of the receiver's network clock it arrived in.</summary>
/// <typeparam name="T">The message type.</typeparam>
public readonly struct ReceivedMessage<T>
    where T : unmanaged, INetMessage
{
    /// <summary>Creates a received message.</summary>
    public ReceivedMessage(ConnectionId from, long tick, T message)
    {
        From = from;
        Tick = tick;
        Message = message;
    }

    /// <summary>The Connection it arrived on: on a Server, the Client that sent it; on a Client, the Server's.</summary>
    public ConnectionId From { get; }

    /// <summary>The receiver's Fixed Update tick when it was taken off the Transport.</summary>
    public long Tick { get; }

    /// <summary>The message, with every Entity field translated to the receiver's Entity.</summary>
    public T Message { get; }
}

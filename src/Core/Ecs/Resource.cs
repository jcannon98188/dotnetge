using System;

namespace DotNetGE.Ecs;

/// <summary>
/// Marks a <c>partial struct</c> as a Resource (ADR 0003 amendment, ADR 0018): a World-held singleton value that Systems take by <c>ref</c> (write) or
/// <c>in</c> (read) and that Snapshots, Recordings and the World hash capture. A Resource is unmanaged plain data, like a Component, and may hold
/// <see cref="TextHandle"/> fields, which are roots of the Text Store sweep. The source generator adds the <see cref="IResource"/> implementation.
/// </summary>
[UnstableApi]
[AttributeUsage(AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
public sealed class ResourceAttribute : Attribute
{
}

/// <summary>
/// Marks a <c>partial struct</c> as an Event (ADR 0003 amendment): a typed value one System sends and others read, in the order a serial run would
/// send it. An Event is unmanaged plain data; the events in flight at a Snapshot are part of it. The source generator adds the <see cref="IEvent"/> implementation.
/// </summary>
[UnstableApi]
[AttributeUsage(AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
public sealed class EventAttribute : Attribute
{
}

/// <summary>Implemented by generated code for every <see cref="ResourceAttribute"/> struct; not meant to be implemented by hand.</summary>
[UnstableApi]
public interface IResource
{
    /// <summary>The generated descriptor of this Resource type (its name, stable id, size and text handle offsets). It is one shared instance per type.</summary>
    static abstract ComponentDescriptor Descriptor { get; }
}

/// <summary>Implemented by generated code for every <see cref="EventAttribute"/> struct; not meant to be implemented by hand.</summary>
[UnstableApi]
public interface IEvent
{
    /// <summary>The generated descriptor of this Event type. It is one shared instance per type.</summary>
    static abstract ComponentDescriptor Descriptor { get; }
}

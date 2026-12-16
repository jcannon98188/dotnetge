using System;
using System.Collections.Generic;

namespace DotNetGE.Particles;

/// <summary>The handle of a registered <see cref="EmitterDefinition"/>, as an <see cref="Emitter"/> Component holds it. 0 is no Definition.</summary>
/// <param name="Value">The handle's number.</param>
[UnstableApi]
public readonly record struct EmitterHandle(int Value)
{
    /// <summary>True when this is no handle at all.</summary>
    public bool IsNull => Value == 0;
}

/// <summary>
/// Where Emitter Definitions are registered for a handle (ADR 0014). A Game registers its Definitions in C#; the text asset format and its bake belong to the asset pipeline and later fill the same
/// registry. A Definition is checked when it is registered and may not change afterwards, so the registry hands out the same object every time.
/// </summary>
[UnstableApi]
public sealed class EmitterRegistry
{
    private readonly List<EmitterDefinition> _definitions = [];

    /// <summary>The number of Definitions registered.</summary>
    public int Count => _definitions.Count;

    /// <summary>Checks <paramref name="definition"/> and registers it; throws <see cref="ArgumentException"/> when it is not valid.</summary>
    public EmitterHandle Register(EmitterDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        definition.Validate();
        _definitions.Add(definition);
        return new EmitterHandle(_definitions.Count);
    }

    /// <summary>The Definition behind <paramref name="handle"/>, or false when the handle is not one of this registry's.</summary>
    public bool TryGet(EmitterHandle handle, out EmitterDefinition definition)
    {
        if (handle.Value >= 1 && handle.Value <= _definitions.Count)
        {
            definition = _definitions[handle.Value - 1];
            return true;
        }

        definition = null!;
        return false;
    }

    /// <summary>The Definition behind <paramref name="handle"/>; throws <see cref="ArgumentException"/> when it is not one of this registry's.</summary>
    public EmitterDefinition Get(EmitterHandle handle) =>
        TryGet(handle, out var definition) ? definition : throw new ArgumentException($"Emitter handle {handle.Value} is not registered.", nameof(handle));
}

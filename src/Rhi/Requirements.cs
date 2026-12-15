using System;
using System.Collections;
using System.Collections.Generic;

namespace DotNetGE.Rhi;

/// <summary>
/// Declares a <see cref="Feature"/> the assembly needs from the GPU (ADR 0022): <c>[assembly: RequireFeature(Feature.ClipDistances)]</c>, or
/// with <see cref="Optional"/> a Feature it can use when present. Engine packages and Renderers put it on their own assemblies and a Game on its
/// Game Module, so the Requirement holds for every Launcher of the same game. The Launcher generator merges every declaration it links and
/// checks the required Features against the linked Backends at build time.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class RequireFeatureAttribute : Attribute
{
    /// <summary>Declares <paramref name="feature"/>.</summary>
    public RequireFeatureAttribute(Feature feature) => Feature = feature;

    /// <summary>The Feature.</summary>
    public Feature Feature { get; }

    /// <summary>True when the assembly can run without the Feature and uses it only when the adapter has it. Required wins over optional when declarations are merged.</summary>
    public bool Optional { get; set; }
}

/// <summary>
/// Declares a minimum <see cref="Limit"/> above the Baseline the assembly needs (ADR 0022): <c>[assembly: RequireLimit(Limit.MaxStorageBuffersPerShaderStage, 10)]</c>.
/// For the two alignment limits, where lower is better, the value is the largest the code tolerates. Limits are checked only at start-up.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class RequireLimitAttribute : Attribute
{
    /// <summary>Declares that <paramref name="limit"/> must be at least (or, for an alignment, at most) <paramref name="value"/>.</summary>
    public RequireLimitAttribute(Limit limit, ulong value)
    {
        Limit = limit;
        Value = value;
    }

    /// <summary>The Limit.</summary>
    public Limit Limit { get; }

    /// <summary>The declared value.</summary>
    public ulong Value { get; }
}

/// <summary>
/// Published by a Backend assembly: the <see cref="Feature"/>s it can ever advertise (ADR 0022). The null Backend publishes every listed Feature.
/// The Launcher generator checks every required Feature against it at build time, and the Backend Conformance Suite checks that a Backend
/// never advertises beyond it.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class BackendFeaturesAttribute : Attribute
{
    /// <summary>Publishes <paramref name="features"/>.</summary>
    public BackendFeaturesAttribute(params Feature[] features) => Features = features;

    /// <summary>The Features the Backend can ever advertise.</summary>
    public Feature[] Features { get; }
}

/// <summary>
/// The Requirements of a Launcher after the generator merged everything it links (ADR 0022): the union of Features with required winning over
/// optional, and one value per Limit. Immutable. The generator emits one as <c>GeneratedRequirements.Merged</c>; the start-up check reads it.
/// </summary>
public sealed class RequirementSet
{
    /// <summary>No Requirements: only the Baseline.</summary>
    public static RequirementSet None { get; } = new([], [], []);

    /// <summary>Creates a set. A Feature in both lists is required; a Limit given twice keeps its stricter value.</summary>
    public RequirementSet(IEnumerable<Feature> required, IEnumerable<Feature> optional, IEnumerable<KeyValuePair<Limit, ulong>> minimumLimits)
    {
        ArgumentNullException.ThrowIfNull(required);
        ArgumentNullException.ThrowIfNull(optional);
        ArgumentNullException.ThrowIfNull(minimumLimits);

        var requiredFeatures = new SortedSet<Feature>(required);
        var optionalFeatures = new SortedSet<Feature>(optional);
        optionalFeatures.ExceptWith(requiredFeatures);
        RequiredFeatures = [.. requiredFeatures];
        OptionalFeatures = [.. optionalFeatures];

        var limits = new SortedDictionary<Limit, ulong>();
        foreach (var (limit, value) in minimumLimits)
        {
            limits[limit] = limits.TryGetValue(limit, out var existing)
                ? (limit.IsLowerBetter() ? Math.Min(existing, value) : Math.Max(existing, value))
                : value;
        }

        MinimumLimits = limits;
    }

    /// <summary>The Features the Game cannot run without, in enum order.</summary>
    public IReadOnlyList<Feature> RequiredFeatures { get; }

    /// <summary>The Features the Game uses when the adapter has them, in enum order, not including any required one.</summary>
    public IReadOnlyList<Feature> OptionalFeatures { get; }

    /// <summary>The declared value of each Limit that has one, in enum order.</summary>
    public IReadOnlyDictionary<Limit, ulong> MinimumLimits { get; }
}

/// <summary>
/// The immutable set of <see cref="Feature"/>s a Device was created with (ADR 0022): every required Feature and the optional ones the adapter had,
/// fixed at start-up and queried by code and by the Shader Variant selector.
/// </summary>
public sealed class FeatureSet : IReadOnlyCollection<Feature>
{
    private readonly bool[] _present = new bool[FeatureNames.All.Count];

    /// <summary>Creates a set of <paramref name="features"/>.</summary>
    public FeatureSet(IEnumerable<Feature> features)
    {
        ArgumentNullException.ThrowIfNull(features);
        foreach (var feature in features)
        {
            _present[(int)feature] = true;
        }
    }

    /// <summary>How many Features are in the set.</summary>
    public int Count
    {
        get
        {
            var count = 0;
            foreach (var present in _present)
            {
                count += present ? 1 : 0;
            }

            return count;
        }
    }

    /// <summary>True when <paramref name="feature"/> is in the set.</summary>
    public bool Has(Feature feature) => (uint)feature < (uint)_present.Length && _present[(int)feature];

    /// <inheritdoc />
    public IEnumerator<Feature> GetEnumerator()
    {
        for (var i = 0; i < _present.Length; i++)
        {
            if (_present[i])
            {
                yield return (Feature)i;
            }
        }
    }

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

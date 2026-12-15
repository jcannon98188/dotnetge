using System;
using System.Collections.Generic;
using DotNetGE.Hosting;
using DotNetGE.Rhi;

namespace DotNetGE.Graphics;

/// <summary>Which kind of adapter the start-up check prefers when more than one meets the Requirements.</summary>
public enum PowerPreference
{
    /// <summary>Prefer a discrete GPU, then an integrated one (the default).</summary>
    HighPerformance = 0,

    /// <summary>Prefer an integrated GPU, then a discrete one.</summary>
    LowPower = 1,
}

/// <summary>A Launcher's settings for the start-up check (ADR 0022).</summary>
public sealed class StartupOptions
{
    /// <summary>Which kind of adapter to prefer. Software adapters stay last either way.</summary>
    public PowerPreference Preference { get; init; }

    /// <summary>A dev-only adapter name that is chosen if it meets the Requirements, whatever the ranking says; null for none.</summary>
    public string? AdapterOverride { get; init; }
}

/// <summary>What the start-up check decided: the adapter, and what its Device is created with.</summary>
public sealed class AdapterSelection
{
    internal AdapterSelection(AdapterInfo adapter, FeatureSet features, Limits limits, IReadOnlyList<string> warnings)
    {
        Adapter = adapter;
        Features = features;
        Limits = limits;
        Warnings = warnings;
    }

    /// <summary>The chosen adapter.</summary>
    public AdapterInfo Adapter { get; }

    /// <summary>The Feature Set the Device is created with: every required Feature and the optional ones the adapter has.</summary>
    public FeatureSet Features { get; }

    /// <summary>The limits the Device is created with: for each Limit exactly the larger of the declared minimum and the Baseline (the smaller, for an alignment), never the adapter's own.</summary>
    public Limits Limits { get; }

    /// <summary>Dev-only warnings, such as a software adapter having been accepted.</summary>
    public IReadOnlyList<string> Warnings { get; }
}

/// <summary>
/// The Requirement check of ADR 0022, run by the Graphics Service while it is constructed, before <c>Game.Initialize</c>, so Game code never sees a
/// Device that lacks a required Feature. It lists the adapters, drops any that fail a Requirement, ranks the rest (discrete, integrated, then software,
/// accepted last with a dev-only warning), honours a power preference and a dev-only adapter override, and freezes what the Device is created with.
/// A machine that cannot meet the Requirements is a <see cref="StartupFailedException"/> carrying the <see cref="ReasonCode"/> and its detail.
/// </summary>
[UnstableApi]
public static class StartupCheck
{
    /// <summary>Chooses the adapter and what to create its Device with.</summary>
    /// <exception cref="StartupFailedException"><see cref="ReasonCode.NoGpuApi"/>, <see cref="ReasonCode.NoSuitableAdapter"/>, <see cref="ReasonCode.FeatureMissing"/> or <see cref="ReasonCode.LimitTooLow"/>.</exception>
    public static AdapterSelection Select(RequirementSet requirements, IAdapterSource machine, StartupOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(requirements);
        ArgumentNullException.ThrowIfNull(machine);
        options ??= new StartupOptions();

        if (!machine.GraphicsApiAvailable)
        {
            throw new StartupFailedException(StartupFailure.NoGpuApi("No WebGPU, Vulkan loader or D3D12 was found."));
        }

        var adapters = Rank(machine.EnumerateAdapters(), options);
        if (adapters.Count == 0)
        {
            throw new StartupFailedException(StartupFailure.NoSuitableAdapter("The machine lists no graphics adapter."));
        }

        if (options.AdapterOverride is not null)
        {
            // The dev override names one adapter: it is that adapter or a failure, never a quiet fall back to another.
            var named = adapters.FindAll(a => a.Name == options.AdapterOverride);
            if (named.Count == 0)
            {
                throw new StartupFailedException(StartupFailure.NoSuitableAdapter($"No adapter is named '{options.AdapterOverride}'."));
            }

            adapters = named;
        }

        StartupFailure? firstFailure = null;
        foreach (var adapter in adapters)
        {
            var failure = Check(requirements, adapter);
            if (failure is null)
            {
                return Create(requirements, adapter);
            }

            firstFailure ??= failure;
        }

        throw new StartupFailedException(firstFailure!);
    }

    private static List<AdapterInfo> Rank(IReadOnlyList<AdapterInfo> adapters, StartupOptions options)
    {
        var ranked = new List<(AdapterInfo Adapter, int Order)>();
        for (var i = 0; i < adapters.Count; i++)
        {
            ranked.Add((adapters[i], i));
        }

        ranked.Sort((left, right) => Compare(left, right, options));
        var result = new List<AdapterInfo>(ranked.Count);
        foreach (var (adapter, _) in ranked)
        {
            result.Add(adapter);
        }

        return result;
    }

    private static int Compare((AdapterInfo Adapter, int Order) left, (AdapterInfo Adapter, int Order) right, StartupOptions options)
    {
        var byKind = Preference(left.Adapter.Kind, options.Preference).CompareTo(Preference(right.Adapter.Kind, options.Preference));
        return byKind != 0 ? byKind : left.Order.CompareTo(right.Order);
    }

    private static int Preference(AdapterKind kind, PowerPreference preference) => kind switch
    {
        AdapterKind.Software => 2,
        AdapterKind.Integrated => preference == PowerPreference.LowPower ? 0 : 1,
        _ => preference == PowerPreference.LowPower ? 1 : 0,
    };

    /// <summary>Null when the adapter meets every Requirement; otherwise the failure that describes how it falls short.</summary>
    private static StartupFailure? Check(RequirementSet requirements, AdapterInfo adapter)
    {
        List<string>? missing = null;
        foreach (var feature in requirements.RequiredFeatures)
        {
            if (!adapter.Features.Has(feature))
            {
                (missing ??= []).Add(feature.ToName());
            }
        }

        List<LimitShortfall>? shortfalls = null;
        foreach (var (limit, required) in requirements.MinimumLimits)
        {
            var actual = adapter.Limits.Get(limit);
            if (!limit.IsMet(required, actual))
            {
                (shortfalls ??= []).Add(new LimitShortfall(limit.ToName(), required, actual));
            }
        }

        if (missing is not null)
        {
            return StartupFailure.FeatureMissing(missing, shortfalls, $"Adapter '{adapter.Name}' lacks required Features.");
        }

        return shortfalls is not null ? StartupFailure.LimitTooLow(shortfalls, $"Adapter '{adapter.Name}' is below the declared minimum limits.") : null;
    }

    private static AdapterSelection Create(RequirementSet requirements, AdapterInfo adapter)
    {
        var features = new List<Feature>(requirements.RequiredFeatures);
        foreach (var feature in requirements.OptionalFeatures)
        {
            if (adapter.Features.Has(feature))
            {
                features.Add(feature);
            }
        }

        var limits = Limits.Baseline;
        foreach (var (limit, declared) in requirements.MinimumLimits)
        {
            var baseline = Limits.Baseline.Get(limit);
            limits = limits.With(limit, limit.IsLowerBetter() ? Math.Min(declared, baseline) : Math.Max(declared, baseline));
        }

        var warnings = new List<string>();
        if (adapter.Kind == AdapterKind.Software)
        {
            warnings.Add($"Software adapter '{adapter.Name}' accepted: it is slow, and is expected only in CI and headless runs.");
        }

        return new AdapterSelection(adapter, new FeatureSet(features), limits, warnings);
    }
}

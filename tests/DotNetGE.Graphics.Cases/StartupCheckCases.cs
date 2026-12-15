using System.Collections.Generic;
using System.Linq;
using DotNetGE.Hosting;
using DotNetGE.Rhi;
using DotNetGE.Rhi.Null;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Graphics.Cases;

/// <summary>
/// The start-up check of ADR 0022, run against fake adapters on the null Backend: which adapter is chosen, what the Device is created with,
/// and the Reason Code and detail of every way the Requirements can fail to be met.
/// </summary>
public static class StartupCheckCases
{
    private static AdapterInfo Adapter(string name, AdapterKind kind, Feature[] features, Limits? limits = null) =>
        new(name, kind, new FeatureSet(features), limits ?? Limits.Baseline);

    private static NullBackend Machine(params AdapterInfo[] adapters) => new(new NullBackendOptions { Adapters = adapters });

    private static RequirementSet Needs(Feature[]? required = null, Feature[]? optional = null, (Limit Limit, ulong Value)[]? limits = null) =>
        new(required ?? [], optional ?? [], (limits ?? []).Select(l => new KeyValuePair<Limit, ulong>(l.Limit, l.Value)));

    [Case]
    public static void A_required_Feature_the_adapter_lacks_is_a_feature_missing_Start_up_Failure()
    {
        var machine = Machine(Adapter("Fake", AdapterKind.Discrete, [Feature.DepthClipControl]));

        var thrown = Assert.Throws<StartupFailedException>(() => StartupCheck.Select(Needs(required: [Feature.ClipDistances, Feature.DepthClipControl]), machine));

        Assert.Equal(ReasonCode.FeatureMissing, thrown.Code);
        Assert.Equal(ReasonCode.FeatureMissing, thrown.Failure.Code);
        Assert.SequenceEqual(["clip-distances"], thrown.Failure.MissingFeatures);
        Assert.True(thrown.Message.Contains("clip-distances"), "the message names the Feature");
        Assert.True(thrown.Message.Contains("feature-missing"), "the message names the Reason Code");
    }

    [Case]
    public static void A_Limit_below_the_declared_minimum_is_limit_too_low_with_required_and_actual_values()
    {
        var machine = Machine(Adapter("Fake", AdapterKind.Discrete, [], Limits.Baseline));

        var thrown = Assert.Throws<StartupFailedException>(() => StartupCheck.Select(Needs(limits: [(Limit.MaxStorageBuffersPerShaderStage, 10UL)]), machine));

        Assert.Equal(ReasonCode.LimitTooLow, thrown.Code);
        var shortfall = thrown.Failure.LimitShortfalls.Single();
        Assert.Equal("maxStorageBuffersPerShaderStage", shortfall.Name);
        Assert.Equal(10UL, shortfall.Required);
        Assert.Equal(8UL, shortfall.Actual);
    }

    [Case]
    public static void An_alignment_Limit_names_the_largest_value_the_code_tolerates()
    {
        var coarse = Machine(Adapter("Coarse", AdapterKind.Discrete, [], Limits.Baseline));

        var thrown = Assert.Throws<StartupFailedException>(() => StartupCheck.Select(Needs(limits: [(Limit.MinUniformBufferOffsetAlignment, 64UL)]), coarse));
        Assert.Equal(ReasonCode.LimitTooLow, thrown.Code);
        Assert.Equal(64UL, thrown.Failure.LimitShortfalls.Single().Required);
        Assert.Equal(256UL, thrown.Failure.LimitShortfalls.Single().Actual);

        var fine = Machine(Adapter("Fine", AdapterKind.Discrete, [], Limits.Baseline with { MinUniformBufferOffsetAlignment = 64 }));
        var selection = StartupCheck.Select(Needs(limits: [(Limit.MinUniformBufferOffsetAlignment, 64UL)]), fine);
        Assert.Equal(64UL, selection.Limits.Get(Limit.MinUniformBufferOffsetAlignment), "created with exactly the declared tolerance");
    }

    [Case]
    public static void Missing_Features_win_over_low_Limits_and_both_appear_in_the_detail()
    {
        var machine = Machine(Adapter("Fake", AdapterKind.Discrete, []));

        var thrown = Assert.Throws<StartupFailedException>(() =>
            StartupCheck.Select(Needs(required: [Feature.TimestampQuery], limits: [(Limit.MaxBindGroups, 8UL)]), machine));

        Assert.Equal(ReasonCode.FeatureMissing, thrown.Code);
        Assert.SequenceEqual(["timestamp-query"], thrown.Failure.MissingFeatures);
        Assert.Equal("maxBindGroups", thrown.Failure.LimitShortfalls.Single().Name);
    }

    [Case]
    public static void No_graphics_API_is_the_no_gpu_api_Reason_Code()
    {
        var machine = new NullBackend(new NullBackendOptions { GraphicsApiAvailable = false });

        var thrown = Assert.Throws<StartupFailedException>(() => StartupCheck.Select(RequirementSet.None, machine));

        Assert.Equal(ReasonCode.NoGpuApi, thrown.Code);
    }

    [Case]
    public static void A_machine_with_no_adapters_is_the_no_suitable_adapter_Reason_Code()
    {
        var thrown = Assert.Throws<StartupFailedException>(() => StartupCheck.Select(RequirementSet.None, Machine([])));

        Assert.Equal(ReasonCode.NoSuitableAdapter, thrown.Code);
    }

    [Case]
    public static void An_adapter_that_fails_a_Requirement_is_dropped_and_the_next_one_is_chosen()
    {
        var machine = Machine(
            Adapter("Strong but old", AdapterKind.Discrete, [Feature.DepthClipControl]),
            Adapter("Newer iGPU", AdapterKind.Integrated, [Feature.ClipDistances]));

        var selection = StartupCheck.Select(Needs(required: [Feature.ClipDistances]), machine);

        Assert.Equal("Newer iGPU", selection.Adapter.Name);
    }

    [Case]
    public static void Adapters_are_ranked_discrete_then_integrated_then_software()
    {
        var machine = Machine(
            Adapter("Soft", AdapterKind.Software, []),
            Adapter("Integrated", AdapterKind.Integrated, []),
            Adapter("Discrete", AdapterKind.Discrete, []));

        Assert.Equal("Discrete", StartupCheck.Select(RequirementSet.None, machine).Adapter.Name);
        Assert.Equal("Integrated", StartupCheck.Select(RequirementSet.None, machine, new StartupOptions { Preference = PowerPreference.LowPower }).Adapter.Name);
    }

    [Case]
    public static void A_software_adapter_is_accepted_last_with_a_dev_only_warning()
    {
        var onlySoftware = Machine(Adapter("lavapipe", AdapterKind.Software, []));
        var selection = StartupCheck.Select(RequirementSet.None, onlySoftware);

        Assert.Equal("lavapipe", selection.Adapter.Name);
        Assert.Equal(1, selection.Warnings.Count);
        Assert.True(selection.Warnings[0].Contains("lavapipe"), "the warning names the adapter");

        var withHardware = Machine(Adapter("lavapipe", AdapterKind.Software, []), Adapter("GPU", AdapterKind.Integrated, []));
        var chosen = StartupCheck.Select(RequirementSet.None, withHardware);
        Assert.Equal("GPU", chosen.Adapter.Name);
        Assert.Equal(0, chosen.Warnings.Count);
    }

    [Case]
    public static void The_dev_adapter_override_picks_the_named_adapter_when_it_meets_the_Requirements()
    {
        var machine = Machine(Adapter("Discrete", AdapterKind.Discrete, []), Adapter("Integrated", AdapterKind.Integrated, [Feature.ClipDistances]));

        Assert.Equal("Integrated", StartupCheck.Select(RequirementSet.None, machine, new StartupOptions { AdapterOverride = "Integrated" }).Adapter.Name);

        var thrown = Assert.Throws<StartupFailedException>(() =>
            StartupCheck.Select(Needs(required: [Feature.ClipDistances]), machine, new StartupOptions { AdapterOverride = "Discrete" }));
        Assert.Equal(ReasonCode.FeatureMissing, thrown.Code);
    }

    [Case]
    public static void The_Device_is_created_with_required_Features_the_present_optional_ones_and_the_larger_of_declared_and_Baseline()
    {
        var machine = Machine(Adapter(
            "GPU",
            AdapterKind.Discrete,
            [Feature.ClipDistances, Feature.TimestampQuery, Feature.DualSourceBlending],
            Limits.Baseline with { MaxStorageBuffersPerShaderStage = 16 }));
        var needs = Needs(
            required: [Feature.ClipDistances],
            optional: [Feature.TimestampQuery, Feature.Float32Filterable],
            limits: [(Limit.MaxStorageBuffersPerShaderStage, 10UL), (Limit.MaxBindGroups, 2UL)]);

        var selection = StartupCheck.Select(needs, machine);

        Assert.True(selection.Features.Has(Feature.ClipDistances), "required Feature");
        Assert.True(selection.Features.Has(Feature.TimestampQuery), "optional Feature the adapter has");
        Assert.False(selection.Features.Has(Feature.Float32Filterable), "optional Feature the adapter lacks");
        Assert.False(selection.Features.Has(Feature.DualSourceBlending), "a Feature nobody declared is not requested even if the adapter has it");
        Assert.Equal(10UL, selection.Limits.Get(Limit.MaxStorageBuffersPerShaderStage), "the declared minimum, not the adapter's 16");
        Assert.Equal(4UL, selection.Limits.Get(Limit.MaxBindGroups), "a declaration below the Baseline still gets the Baseline");
        Assert.Equal(Limits.Baseline.MaxTextureDimension2D, selection.Limits.MaxTextureDimension2D);
    }

    [Case]
    public static void An_adapter_with_ASTC_and_no_BC_meets_an_ASTC_Requirement_and_fails_a_BC_one()
    {
        var mobile = Machine(Adapter("Mobile", AdapterKind.Integrated, [Feature.TextureCompressionAstc]));

        var astc = StartupCheck.Select(Needs(required: [Feature.TextureCompressionAstc]), mobile);
        Assert.True(astc.Features.Has(Feature.TextureCompressionAstc), "ASTC is in the Feature Set");
        Assert.False(astc.Features.Has(Feature.TextureCompressionBc), "BC is not");

        var bc = Assert.Throws<StartupFailedException>(() => StartupCheck.Select(Needs(required: [Feature.TextureCompressionBc]), mobile));
        Assert.Equal(ReasonCode.FeatureMissing, bc.Code);
        Assert.SequenceEqual(["texture-compression-bc"], bc.Failure.MissingFeatures);
    }

    [Case]
    public static void Reason_Codes_have_stable_kebab_case_names()
    {
        Assert.SequenceEqual(
            ["no-gpu-api", "no-suitable-adapter", "feature-missing", "limit-too-low", "device-lost", "version-mismatch", "boot-failed"],
            new[]
            {
                ReasonCode.NoGpuApi, ReasonCode.NoSuitableAdapter, ReasonCode.FeatureMissing, ReasonCode.LimitTooLow,
                ReasonCode.DeviceLost, ReasonCode.VersionMismatch, ReasonCode.BootFailed,
            }.Select(c => c.ToName()));
    }

    [Case]
    public static void The_headless_layer_reports_a_Start_up_Failure_by_throwing_StartupFailedException_with_the_code_and_detail()
    {
        var layer = new DotNetGE.Platform.Headless.HeadlessPlatformLayer();
        var failure = StartupFailure.FeatureMissing(["clip-distances"]);

        var thrown = Assert.Throws<StartupFailedException>(() => StartupPresenter.Present(layer, failure));

        Assert.Equal(ReasonCode.FeatureMissing, thrown.Code);
        Assert.SequenceEqual(["clip-distances"], thrown.Failure.MissingFeatures);
    }

    [Case]
    public static void A_layer_with_its_own_presenter_gets_the_failure_instead_of_an_exception()
    {
        var layer = new RecordingLayer();
        var failure = StartupFailure.BootFailed("the runtime failed to load");

        StartupPresenter.Present(layer, failure);

        Assert.Equal(1, layer.Presented.Count);
        Assert.Equal(ReasonCode.BootFailed, layer.Presented[0].Code);
    }

    [Case]
    public static void A_layer_written_against_another_interface_version_is_a_version_mismatch()
    {
        var thrown = Assert.Throws<StartupFailedException>(() => StartupPresenter.VerifyInterfaceVersion(new RecordingLayer { InterfaceVersion = PlatformInterface.Version + 1 }));

        Assert.Equal(ReasonCode.VersionMismatch, thrown.Code);
        StartupPresenter.VerifyInterfaceVersion(new RecordingLayer());
    }

    private sealed class RecordingLayer : IPlatformLayer, IStartupPresenter
    {
        public List<StartupFailure> Presented { get; } = [];

        public int InterfaceVersion { get; init; } = PlatformInterface.Version;

        public PlatformInfo Info { get; } = new("Recording", PlatformKind.Other);

        public void Run(Game game)
        {
        }

        public void Present(StartupFailure failure) => Presented.Add(failure);
    }
}

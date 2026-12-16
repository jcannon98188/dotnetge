using System.Collections.Generic;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Conformance.Rhi;

/// <summary>API-semantics Cases for handles, deferred destruction, Queue writes and descriptor validation (ADR 0008).</summary>
public static class ResourceLifetimeCases
{
    [Case(RhiCapabilities.ApiSemantics)]
    public static void Fresh_handles_are_non_null_and_distinct()
    {
        var device = RhiConformance.NewDevice();

        var a = Gpu.Buffer(device);
        var b = Gpu.Buffer(device);

        Assert.False(a.IsNull);
        Assert.False(b.IsNull);
        Assert.NotEqual(a, b);
        Assert.Equal(1u, GpuHandle.Generation(a.Value));
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void A_reused_slot_gets_a_new_generation_so_the_old_handle_never_matches()
    {
        var device = RhiConformance.NewDevice();
        var old = Gpu.Buffer(device);
        device.Destroy(old);
        Gpu.EndFrames(device, device.FramesInFlight);

        var fresh = Gpu.Buffer(device);

        Assert.Equal(GpuHandle.Slot(old.Value), GpuHandle.Slot(fresh.Value));
        Assert.Equal(2u, GpuHandle.Generation(fresh.Value));
        Assert.NotEqual(old, fresh);
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void A_stale_handle_is_reported_and_the_reused_slot_is_unaffected()
    {
        var device = RhiConformance.NewDevice();
        var old = Gpu.Buffer(device);
        device.Destroy(old);
        Gpu.EndFrames(device, device.FramesInFlight);
        var fresh = Gpu.Buffer(device);

        device.Queue.WriteBuffer(old, 0, Gpu.Blob);
        RhiConformance.Reported(device, ValidationError.StaleHandle);

        device.Queue.WriteBuffer(fresh, 0, Gpu.Blob);
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Destruction_is_deferred_until_no_in_flight_frame_can_use_the_resource()
    {
        var device = RhiConformance.NewDevice();
        Assert.Equal(2, device.FramesInFlight);
        var buffer = Gpu.Buffer(device);
        device.Destroy(buffer);

        // Destroyed but not yet gone: new work may not use it, and its slot is not reused yet.
        device.Queue.WriteBuffer(buffer, 0, Gpu.Blob);
        RhiConformance.Reported(device, ValidationError.UseAfterDestroy);
        device.EndFrame();
        var other = Gpu.Buffer(device);
        Assert.NotEqual(GpuHandle.Slot(buffer.Value), GpuHandle.Slot(other.Value));
        device.Queue.WriteBuffer(buffer, 0, Gpu.Blob);
        RhiConformance.Reported(device, ValidationError.UseAfterDestroy);

        // After the frames-in-flight window the resource is really destroyed and the handle is stale.
        device.EndFrame();
        device.Queue.WriteBuffer(buffer, 0, Gpu.Blob);
        RhiConformance.Reported(device, ValidationError.StaleHandle);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void The_frames_in_flight_window_is_configurable()
    {
        var device = RhiConformance.NewDevice(new DeviceOptions { FramesInFlight = 1 });
        var buffer = Gpu.Buffer(device);
        device.Destroy(buffer);

        // A Backend that executes work asynchronously completes the Frame some time after it ends, and a resource is really destroyed only then: wait for it.
        device.EndFrame();
        device.WaitIdle();
        device.Queue.WriteBuffer(buffer, 0, Gpu.Blob);

        RhiConformance.Reported(device, ValidationError.StaleHandle);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void The_null_handle_is_reported_by_name()
    {
        var device = RhiConformance.NewDevice();

        device.Queue.WriteBuffer(default, 0, Gpu.Blob);

        RhiConformance.Reported(device, ValidationError.NullHandle);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Destroying_twice_is_reported_and_a_destroyed_handle_cannot_be_revived()
    {
        var device = RhiConformance.NewDevice();
        var buffer = Gpu.Buffer(device);

        device.Destroy(buffer);
        device.Destroy(buffer);

        RhiConformance.Reported(device, ValidationError.DoubleDestroy);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Destroying_the_null_or_a_stale_handle_is_reported()
    {
        var device = RhiConformance.NewDevice();
        var buffer = Gpu.Buffer(device);
        device.Destroy(buffer);
        Gpu.EndFrames(device, device.FramesInFlight);

        device.Destroy(default(BufferHandle));
        device.Destroy(buffer);

        RhiConformance.Reported(device, ValidationError.NullHandle, ValidationError.StaleHandle);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Every_resource_kind_has_generational_handles_and_deferred_destruction()
    {
        var device = RhiConformance.NewDevice();
        var texture = Gpu.Texture(device);
        var sampler = device.CreateSampler(new SamplerDescriptor());
        var shader = Gpu.Shader(device);
        var layout = Gpu.Layout(device, Gpu.Uniform(0));
        var pipelineLayout = Gpu.PipelineLayout(device, layout);
        var uniforms = Gpu.Buffer(device, 256, BufferUsage.Uniform);
        var group = device.CreateBindGroup(new BindGroupDescriptor(layout, [BindGroupEntry.ForBuffer(0, uniforms)]));
        var render = Gpu.RenderPipeline(device, pipelineLayout);
        var compute = Gpu.ComputePipeline(device, pipelineLayout);
        RhiConformance.Clean(device);

        device.Destroy(texture);
        device.Destroy(sampler);
        device.Destroy(shader);
        device.Destroy(group);
        device.Destroy(render);
        device.Destroy(compute);
        device.Destroy(pipelineLayout);
        device.Destroy(layout);
        device.Destroy(uniforms);
        RhiConformance.Clean(device);
        Gpu.EndFrames(device, device.FramesInFlight);

        device.Destroy(texture);
        device.Destroy(sampler);
        device.Destroy(shader);
        device.Destroy(group);
        device.Destroy(render);
        device.Destroy(compute);
        device.Destroy(pipelineLayout);
        device.Destroy(layout);
        var names = new List<string>();
        foreach (var d in device.TakeDiagnostics())
        {
            names.Add(d.Name);
        }

        Assert.Equal(8, names.Count);
        Assert.True(names.TrueForAll(n => n == "StaleHandle"), "every handle kind is stale after the frames-in-flight window");
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Invalid_buffer_descriptors_are_reported_and_yield_the_null_handle()
    {
        var device = RhiConformance.NewDevice();
        var limit = device.Limits.MaxBufferSize;

        Assert.True(device.CreateBuffer(new BufferDescriptor(0, BufferUsage.CopyDst)).IsNull);
        Assert.True(device.CreateBuffer(new BufferDescriptor(16, BufferUsage.None)).IsNull);
        Assert.True(device.CreateBuffer(new BufferDescriptor(limit + 1, BufferUsage.CopyDst)).IsNull);

        RhiConformance.Reported(device, ValidationError.InvalidBufferDescriptor, ValidationError.InvalidBufferDescriptor, ValidationError.InvalidBufferDescriptor);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Invalid_texture_descriptors_are_reported_and_yield_the_null_handle()
    {
        var device = RhiConformance.NewDevice();
        var limit = device.Limits.MaxTextureDimension2D;
        const TextureUsage Usage = TextureUsage.TextureBinding;

        Assert.True(device.CreateTexture(new TextureDescriptor(0, 4, TextureFormat.Rgba8Unorm, Usage)).IsNull);
        Assert.True(device.CreateTexture(new TextureDescriptor(limit + 1, 4, TextureFormat.Rgba8Unorm, Usage)).IsNull);
        Assert.True(device.CreateTexture(new TextureDescriptor(4, 4, TextureFormat.Undefined, Usage)).IsNull);
        Assert.True(device.CreateTexture(new TextureDescriptor(4, 4, TextureFormat.Rgba8Unorm, TextureUsage.None)).IsNull);
        Assert.True(device.CreateTexture(new TextureDescriptor(4, 4, TextureFormat.Rgba8Unorm, Usage, MipLevelCount: 4)).IsNull);
        Assert.True(device.CreateTexture(new TextureDescriptor(4, 4, TextureFormat.Rgba8Unorm, Usage, DepthOrArrayLayers: 0)).IsNull);

        Assert.Equal(6, device.TakeDiagnostics().Count);
        Assert.False(device.CreateTexture(new TextureDescriptor(4, 4, TextureFormat.Rgba8Unorm, Usage, MipLevelCount: 3)).IsNull);
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void An_empty_or_untagged_shader_module_is_reported()
    {
        var device = RhiConformance.NewDevice();

        Assert.True(device.CreateShaderModule(new ShaderModuleDescriptor(ShaderFormat.Wgsl, default)).IsNull);
        Assert.True(device.CreateShaderModule(new ShaderModuleDescriptor(ShaderFormat.Undefined, Gpu.Blob)).IsNull);

        RhiConformance.Reported(device, ValidationError.InvalidShaderModule, ValidationError.InvalidShaderModule);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Queue_writes_must_match_the_buffers_usage_alignment_and_size()
    {
        var device = RhiConformance.NewDevice();
        var writable = Gpu.Buffer(device, 16, BufferUsage.CopyDst);
        var readOnly = Gpu.Buffer(device, 16, BufferUsage.Vertex);

        device.Queue.WriteBuffer(writable, 0, Gpu.Blob);
        RhiConformance.Clean(device);

        device.Queue.WriteBuffer(readOnly, 0, Gpu.Blob);
        device.Queue.WriteBuffer(writable, 2, Gpu.Blob);
        device.Queue.WriteBuffer(writable, 0, new byte[] { 1, 2, 3 });
        device.Queue.WriteBuffer(writable, 12, Gpu.Blob);

        RhiConformance.Reported(device, ValidationError.BufferUsageMismatch, ValidationError.WriteRangeInvalid, ValidationError.WriteRangeInvalid, ValidationError.BufferOutOfBounds);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Texture_writes_must_match_the_textures_usage_and_region()
    {
        var device = RhiConformance.NewDevice();
        var texture = Gpu.Texture(device, TextureUsage.CopyDst | TextureUsage.TextureBinding, size: 4);
        var noCopy = Gpu.Texture(device, TextureUsage.TextureBinding, size: 4);
        var pixels = new byte[4 * 4 * 4];

        device.Queue.WriteTexture(texture, new TextureWriteRegion(0, 0, 0, 4, 4, 16), pixels);
        RhiConformance.Clean(device);

        device.Queue.WriteTexture(noCopy, new TextureWriteRegion(0, 0, 0, 4, 4, 16), pixels);
        device.Queue.WriteTexture(texture, new TextureWriteRegion(0, 2, 0, 4, 4, 16), pixels);
        device.Queue.WriteTexture(texture, new TextureWriteRegion(1, 0, 0, 4, 4, 16), pixels);
        device.Queue.WriteTexture(texture, new TextureWriteRegion(0, 0, 0, 4, 4, 16), new byte[10]);
        device.Queue.WriteTexture(texture, new TextureWriteRegion(0, 0, 0, 4, 4, 8), pixels);

        RhiConformance.Reported(
            device,
            ValidationError.TextureUsageMismatch,
            ValidationError.TextureRegionInvalid,
            ValidationError.TextureRegionInvalid,
            ValidationError.TextureRegionInvalid,
            ValidationError.TextureRegionInvalid);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Diagnostics_have_stable_names_messages_and_reach_the_sink()
    {
        var seen = new List<ValidationDiagnostic>();
        var device = RhiConformance.NewDevice(new DeviceOptions { DiagnosticSink = seen.Add });

        device.Queue.WriteBuffer(default, 0, Gpu.Blob);

        Assert.Equal(1, seen.Count);
        Assert.Equal("NullHandle", seen[0].Name);
        Assert.True(seen[0].Message.Length > 0, "a diagnostic explains itself");
        Assert.True(seen[0].ToString().StartsWith("RHI NullHandle:", System.StringComparison.Ordinal), "the one-line form starts with the name");
        Assert.Equal(1, device.TakeDiagnostics().Count);
        Assert.Equal(0, device.TakeDiagnostics().Count);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void The_validation_layer_can_be_switched_off()
    {
        var device = RhiConformance.NewDevice(new DeviceOptions { Validation = false });
        var buffer = Gpu.Buffer(device);

        device.Destroy(buffer);
        device.Queue.WriteBuffer(buffer, 0, Gpu.Blob);

        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void The_device_exposes_the_limits_and_features_the_backend_was_created_with()
    {
        var device = RhiConformance.NewDevice();

        Assert.True(device.Limits.MaxBindGroups >= Limits.Baseline.MaxBindGroups, "a Backend guarantees at least the Baseline");
        Assert.True(device.Limits.MaxTextureDimension2D >= Limits.Baseline.MaxTextureDimension2D, "a Backend guarantees at least the Baseline");
        Assert.NotNull(device.Features);
    }
}

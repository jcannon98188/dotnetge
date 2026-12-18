using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Conformance.Rhi;

/// <summary>API-semantics Cases for bind group layouts, pipeline layouts, bind groups and pipeline descriptors (ADR 0008).</summary>
public static class BindLayoutCases
{
    [Case(RhiCapabilities.ApiSemantics)]
    public static void Invalid_bind_group_layouts_are_reported()
    {
        var device = RhiConformance.NewDevice();

        Assert.True(Gpu.Layout(device, Gpu.Uniform(0), Gpu.Uniform(0)).IsNull);
        Assert.True(Gpu.Layout(device, new BindGroupLayoutEntry(0, ShaderStage.None, BindingKind.UniformBuffer)).IsNull);
        Assert.True(Gpu.Layout(device, new BindGroupLayoutEntry(0, ShaderStage.Fragment, BindingKind.SampledTexture, HasDynamicOffset: true)).IsNull);
        Assert.True(Gpu.Layout(device, new BindGroupLayoutEntry(0, ShaderStage.Fragment, (BindingKind)99)).IsNull);

        RhiConformance.Reported(
            device,
            ValidationError.InvalidBindGroupLayout,
            ValidationError.InvalidBindGroupLayout,
            ValidationError.InvalidBindGroupLayout,
            ValidationError.InvalidBindGroupLayout);
        Assert.False(Gpu.Layout(device, Gpu.Uniform(0), new BindGroupLayoutEntry(1, ShaderStage.Fragment, BindingKind.Sampler), new BindGroupLayoutEntry(2, ShaderStage.Fragment, BindingKind.SampledTexture)).IsNull);
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void A_pipeline_layout_is_bounded_by_the_bind_group_and_dynamic_buffer_limits()
    {
        var device = RhiConformance.NewDevice();
        var plain = Gpu.Layout(device, Gpu.Uniform(0));
        var dynamicHeavy = Gpu.Layout(device, Gpu.Uniform(0, dynamic: true), Gpu.Uniform(1, dynamic: true), Gpu.Uniform(2, dynamic: true));
        var tooMany = new BindGroupLayoutHandle[device.Limits.MaxBindGroups + 1];
        System.Array.Fill(tooMany, plain);

        Assert.True(device.CreatePipelineLayout(new PipelineLayoutDescriptor(tooMany)).IsNull);
        Assert.True(device.CreatePipelineLayout(new PipelineLayoutDescriptor([dynamicHeavy, dynamicHeavy, dynamicHeavy])).IsNull);
        Assert.True(device.CreatePipelineLayout(new PipelineLayoutDescriptor([plain, default])).IsNull);

        RhiConformance.Reported(device, ValidationError.InvalidPipelineLayout, ValidationError.InvalidPipelineLayout, ValidationError.NullHandle);
        Assert.False(device.CreatePipelineLayout(new PipelineLayoutDescriptor([dynamicHeavy, dynamicHeavy])).IsNull);
        Assert.False(device.CreatePipelineLayout(new PipelineLayoutDescriptor([])).IsNull);
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void A_bind_group_must_provide_exactly_what_its_layout_declares()
    {
        var device = RhiConformance.NewDevice();
        var uniforms = Gpu.Buffer(device, 512, BufferUsage.Uniform);
        var texture = Gpu.Texture(device, TextureUsage.TextureBinding);
        var sampler = device.CreateSampler(new SamplerDescriptor());
        var layout = Gpu.Layout(device, Gpu.Uniform(0), new BindGroupLayoutEntry(1, ShaderStage.Fragment, BindingKind.SampledTexture), new BindGroupLayoutEntry(2, ShaderStage.Fragment, BindingKind.Sampler));
        BindGroupEntry[] complete = [BindGroupEntry.ForBuffer(0, uniforms, 0, 256), BindGroupEntry.ForTexture(1, texture), BindGroupEntry.ForSampler(2, sampler)];

        Assert.False(device.CreateBindGroup(new BindGroupDescriptor(layout, complete)).IsNull);
        RhiConformance.Clean(device);

        Assert.True(device.CreateBindGroup(new BindGroupDescriptor(layout, [complete[0], complete[1]])).IsNull);
        Assert.True(device.CreateBindGroup(new BindGroupDescriptor(layout, [complete[0], complete[1], complete[2], BindGroupEntry.ForSampler(3, sampler)])).IsNull);
        Assert.True(device.CreateBindGroup(new BindGroupDescriptor(layout, [complete[0], complete[1], complete[2], complete[2]])).IsNull);
        Assert.True(device.CreateBindGroup(new BindGroupDescriptor(layout, [complete[0], BindGroupEntry.ForSampler(1, sampler), complete[2]])).IsNull);
        Assert.True(device.CreateBindGroup(new BindGroupDescriptor(layout, [complete[0], new BindGroupEntry(1, default, texture, sampler, 0, 0), complete[2]])).IsNull);

        RhiConformance.Reported(
            device,
            ValidationError.BindGroupLayoutMismatch,
            ValidationError.BindGroupLayoutMismatch,
            ValidationError.BindGroupLayoutMismatch,
            ValidationError.BindGroupLayoutMismatch,
            ValidationError.BindGroupLayoutMismatch);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Bound_resources_must_have_the_usage_the_binding_needs()
    {
        var device = RhiConformance.NewDevice();
        var vertexOnly = Gpu.Buffer(device, 512, BufferUsage.Vertex);
        var storage = Gpu.Buffer(device, 512, BufferUsage.Storage);
        var sampledOnly = Gpu.Texture(device, TextureUsage.RenderAttachment);
        var uniformLayout = Gpu.Layout(device, Gpu.Uniform(0));
        var storageLayout = Gpu.Layout(device, new BindGroupLayoutEntry(0, ShaderStage.Compute, BindingKind.StorageBuffer));
        var textureLayout = Gpu.Layout(device, new BindGroupLayoutEntry(0, ShaderStage.Fragment, BindingKind.SampledTexture));

        Assert.True(device.CreateBindGroup(new BindGroupDescriptor(uniformLayout, [BindGroupEntry.ForBuffer(0, vertexOnly)])).IsNull);
        Assert.True(device.CreateBindGroup(new BindGroupDescriptor(uniformLayout, [BindGroupEntry.ForBuffer(0, storage)])).IsNull);
        Assert.True(device.CreateBindGroup(new BindGroupDescriptor(storageLayout, [BindGroupEntry.ForBuffer(0, vertexOnly)])).IsNull);
        Assert.True(device.CreateBindGroup(new BindGroupDescriptor(textureLayout, [BindGroupEntry.ForTexture(0, sampledOnly)])).IsNull);

        RhiConformance.Reported(
            device,
            ValidationError.BufferUsageMismatch,
            ValidationError.BufferUsageMismatch,
            ValidationError.BufferUsageMismatch,
            ValidationError.TextureUsageMismatch);
        Assert.False(device.CreateBindGroup(new BindGroupDescriptor(storageLayout, [BindGroupEntry.ForBuffer(0, storage)])).IsNull);
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void A_sampled_texture_binding_declares_a_sample_type_the_bound_texture_must_satisfy()
    {
        var device = RhiConformance.NewDevice();
        var color = Gpu.Texture(device, TextureUsage.TextureBinding);
        var depth = Gpu.Texture(device, TextureUsage.TextureBinding | TextureUsage.RenderAttachment, TextureFormat.Depth32Float);
        var floatLayout = Gpu.Layout(device, new BindGroupLayoutEntry(0, ShaderStage.Fragment, BindingKind.SampledTexture));
        var unfilterableLayout = Gpu.Layout(device, new BindGroupLayoutEntry(0, ShaderStage.Fragment, BindingKind.SampledTexture, SampleType: TextureSampleType.UnfilterableFloat));
        var depthLayout = Gpu.Layout(device, new BindGroupLayoutEntry(0, ShaderStage.Fragment, BindingKind.SampledTexture, SampleType: TextureSampleType.Depth));

        Assert.True(device.CreateBindGroup(new BindGroupDescriptor(floatLayout, [BindGroupEntry.ForTexture(0, depth)])).IsNull);
        Assert.True(device.CreateBindGroup(new BindGroupDescriptor(depthLayout, [BindGroupEntry.ForTexture(0, color)])).IsNull);
        Assert.True(Gpu.Layout(device, new BindGroupLayoutEntry(0, ShaderStage.Fragment, BindingKind.SampledTexture, SampleType: (TextureSampleType)99)).IsNull);
        Assert.True(Gpu.Layout(device, new BindGroupLayoutEntry(0, ShaderStage.Fragment, BindingKind.Sampler, SampleType: TextureSampleType.Depth)).IsNull);

        RhiConformance.Reported(
            device,
            ValidationError.BindGroupLayoutMismatch,
            ValidationError.BindGroupLayoutMismatch,
            ValidationError.InvalidBindGroupLayout,
            ValidationError.InvalidBindGroupLayout);
        Assert.False(device.CreateBindGroup(new BindGroupDescriptor(floatLayout, [BindGroupEntry.ForTexture(0, color)])).IsNull);
        Assert.False(device.CreateBindGroup(new BindGroupDescriptor(unfilterableLayout, [BindGroupEntry.ForTexture(0, color)])).IsNull);
        Assert.False(device.CreateBindGroup(new BindGroupDescriptor(unfilterableLayout, [BindGroupEntry.ForTexture(0, depth)])).IsNull);
        Assert.False(device.CreateBindGroup(new BindGroupDescriptor(depthLayout, [BindGroupEntry.ForTexture(0, depth)])).IsNull);
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Buffer_binding_ranges_are_checked_against_the_buffer_the_limits_and_the_alignment()
    {
        var device = RhiConformance.NewDevice();
        var limits = device.Limits;
        var small = Gpu.Buffer(device, 1024, BufferUsage.Uniform);
        var huge = Gpu.Buffer(device, limits.MaxUniformBufferBindingSize * 2, BufferUsage.Uniform);
        var layout = Gpu.Layout(device, new BindGroupLayoutEntry(0, ShaderStage.Vertex, BindingKind.UniformBuffer, MinBindingSize: 128));
        BindGroupHandle Group(BufferHandle buffer, ulong offset, ulong size) =>
            device.CreateBindGroup(new BindGroupDescriptor(layout, [BindGroupEntry.ForBuffer(0, buffer, offset, size)]));

        Assert.False(Group(small, 0, 0).IsNull);
        Assert.False(Group(small, 256, 768).IsNull);
        Assert.False(Group(huge, 0, limits.MaxUniformBufferBindingSize).IsNull);
        RhiConformance.Clean(device);

        Assert.True(Group(small, 256, 1024).IsNull);
        Assert.True(Group(small, 2048, 0).IsNull);
        Assert.True(Group(small, 1024, 0).IsNull);
        Assert.True(Group(small, 128, 256).IsNull);
        Assert.True(Group(huge, 0, 0).IsNull);
        Assert.True(Group(small, 0, 64).IsNull);

        RhiConformance.Reported(
            device,
            ValidationError.BindingOutOfBounds,
            ValidationError.BindingOutOfBounds,
            ValidationError.BindingOutOfBounds,
            ValidationError.BindingOutOfBounds,
            ValidationError.BindingOutOfBounds,
            ValidationError.BindingOutOfBounds);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Layouts_and_resources_in_descriptors_must_be_live()
    {
        var device = RhiConformance.NewDevice();
        var layout = Gpu.Layout(device, Gpu.Uniform(0));
        var buffer = Gpu.Buffer(device, 256, BufferUsage.Uniform);
        var doomed = Gpu.Layout(device, Gpu.Uniform(0));
        device.Destroy(doomed);

        Assert.True(device.CreateBindGroup(new BindGroupDescriptor(doomed, [BindGroupEntry.ForBuffer(0, buffer)])).IsNull);
        Assert.True(device.CreateBindGroup(new BindGroupDescriptor(default, [BindGroupEntry.ForBuffer(0, buffer)])).IsNull);
        Assert.True(device.CreateBindGroup(new BindGroupDescriptor(layout, [BindGroupEntry.ForBuffer(0, new BufferHandle(0x0000_0007_0000_0003))])).IsNull);
        Assert.True(device.CreatePipelineLayout(new PipelineLayoutDescriptor([doomed])).IsNull);

        RhiConformance.Reported(device, ValidationError.UseAfterDestroy, ValidationError.NullHandle, ValidationError.StaleHandle, ValidationError.UseAfterDestroy);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Invalid_render_pipelines_are_reported()
    {
        var device = RhiConformance.NewDevice();
        var layout = Gpu.PipelineLayout(device, Gpu.Layout(device, Gpu.Uniform(0)));
        var shader = Gpu.Shader(device);
        var vertex = new ProgrammableStage(shader, "vs");
        var fragment = new ProgrammableStage(shader, "fs");

        RenderPipelineHandle Make(PipelineLayoutHandle pipelineLayout, ProgrammableStage vertexStage, RenderPipelineDescriptor? template = null)
        {
            var baseline = template ?? new RenderPipelineDescriptor(pipelineLayout, vertexStage) { Fragment = fragment, ColorFormats = [TextureFormat.Rgba8Unorm] };
            return device.CreateRenderPipeline(baseline with { Layout = pipelineLayout, Vertex = vertexStage });
        }

        Assert.False(Make(layout, vertex).IsNull);
        RhiConformance.Clean(device);

        Assert.True(Make(default, vertex).IsNull);
        Assert.True(Make(layout, new ProgrammableStage(default, "vs")).IsNull);
        Assert.True(Make(layout, new ProgrammableStage(shader, string.Empty)).IsNull);
        Assert.True(Make(layout, vertex, new RenderPipelineDescriptor(layout, vertex) { ColorFormats = [TextureFormat.Rgba8Unorm] }).IsNull);
        Assert.True(Make(layout, vertex, new RenderPipelineDescriptor(layout, vertex) { Fragment = fragment, ColorFormats = [TextureFormat.Depth32Float] }).IsNull);
        Assert.True(Make(layout, vertex, new RenderPipelineDescriptor(layout, vertex) { Fragment = fragment, ColorFormats = [TextureFormat.Rgba8Unorm], DepthFormat = TextureFormat.Rgba8Unorm }).IsNull);
        Assert.True(Make(layout, vertex, new RenderPipelineDescriptor(layout, vertex) { Fragment = fragment, ColorFormats = new TextureFormat[device.Limits.MaxColorAttachments + 1] }).IsNull);

        RhiConformance.Reported(
            device,
            ValidationError.NullHandle,
            ValidationError.NullHandle,
            ValidationError.InvalidRenderPipeline,
            ValidationError.InvalidRenderPipeline,
            ValidationError.InvalidRenderPipeline,
            ValidationError.InvalidRenderPipeline,
            ValidationError.InvalidRenderPipeline);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Invalid_compute_pipelines_are_reported()
    {
        var device = RhiConformance.NewDevice();
        var layout = Gpu.PipelineLayout(device);
        var shader = Gpu.Shader(device);

        Assert.False(device.CreateComputePipeline(new ComputePipelineDescriptor(layout, new ProgrammableStage(shader, "main"))).IsNull);
        RhiConformance.Clean(device);

        Assert.True(device.CreateComputePipeline(new ComputePipelineDescriptor(default, new ProgrammableStage(shader, "main"))).IsNull);
        Assert.True(device.CreateComputePipeline(new ComputePipelineDescriptor(layout, new ProgrammableStage(default, "main"))).IsNull);
        Assert.True(device.CreateComputePipeline(new ComputePipelineDescriptor(layout, new ProgrammableStage(shader, string.Empty))).IsNull);

        RhiConformance.Reported(device, ValidationError.NullHandle, ValidationError.NullHandle, ValidationError.InvalidComputePipeline);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Structurally_equal_bind_group_layouts_are_interchangeable_and_different_ones_are_not()
    {
        var device = RhiConformance.NewDevice();
        var a = Gpu.Layout(device, Gpu.Uniform(0), new BindGroupLayoutEntry(1, ShaderStage.Fragment, BindingKind.Sampler));
        var b = Gpu.Layout(device, new BindGroupLayoutEntry(1, ShaderStage.Fragment, BindingKind.Sampler), Gpu.Uniform(0));
        var c = Gpu.Layout(device, Gpu.Uniform(0, dynamic: true), new BindGroupLayoutEntry(1, ShaderStage.Fragment, BindingKind.Sampler));
        var buffer = Gpu.Buffer(device, 256, BufferUsage.Uniform);
        var sampler = device.CreateSampler(new SamplerDescriptor());
        BindGroupEntry[] entries = [BindGroupEntry.ForBuffer(0, buffer, 0, 256), BindGroupEntry.ForSampler(1, sampler)];
        var group = device.CreateBindGroup(new BindGroupDescriptor(b, entries));
        var pipeline = Gpu.RenderPipeline(device, Gpu.PipelineLayout(device, a));
        var wrong = device.CreateBindGroup(new BindGroupDescriptor(c, entries));
        var target = Gpu.Texture(device, TextureUsage.RenderAttachment);
        var vertices = Gpu.Buffer(device);

        var encoder = device.CreateCommandEncoder();
        var pass = encoder.BeginRenderPass(Gpu.PassTo(target));
        pass.SetPipeline(pipeline);
        pass.SetVertexBuffer(0, vertices);
        pass.SetBindGroup(0, group);
        pass.Draw(3);
        RhiConformance.Clean(device);

        pass.SetBindGroup(0, wrong, [0u]);
        pass.Draw(3);
        RhiConformance.Reported(device, ValidationError.BindGroupIncompatibleWithPipeline);
    }
}

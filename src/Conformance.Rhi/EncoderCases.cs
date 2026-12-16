using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Conformance.Rhi;

/// <summary>API-semantics Cases for single-use Command Encoders, passes and the commands recorded into them (ADR 0008).</summary>
public static class EncoderCases
{
    [Case(RhiCapabilities.ApiSemantics)]
    public static void A_well_formed_frame_records_and_submits_without_diagnostics()
    {
        var rig = Rig.Create(RhiConformance.NewDevice());
        var device = rig.Device;
        var indices = Gpu.Buffer(device, 64, BufferUsage.Index | BufferUsage.CopyDst);
        var copySource = Gpu.Buffer(device, 64, BufferUsage.CopySrc);
        var copyTarget = Gpu.Buffer(device, 64, BufferUsage.CopyDst);
        var computePipeline = Gpu.ComputePipeline(device, rig.PipelineLayout);

        var encoder = device.CreateCommandEncoder("frame");
        var pass = encoder.BeginRenderPass(Gpu.PassTo(rig.Target));
        pass.SetPipeline(rig.Pipeline);
        pass.SetBindGroup(0, rig.Group);
        pass.SetVertexBuffer(0, rig.Vertices);
        pass.Draw(3);
        pass.SetIndexBuffer(indices, IndexFormat.Uint16);
        pass.DrawIndexed(6);
        pass.End();
        var compute = encoder.BeginComputePass("work");
        compute.SetPipeline(computePipeline);
        compute.SetBindGroup(0, rig.Group);
        compute.Dispatch(8, 8);
        compute.End();
        encoder.CopyBufferToBuffer(copySource, 0, copyTarget, 0, 64);
        encoder.Finish();
        device.Queue.Submit(encoder);
        device.EndFrame();

        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void An_encoder_is_single_use_and_a_second_submit_is_reported()
    {
        var device = RhiConformance.NewDevice();
        var encoder = device.CreateCommandEncoder();
        encoder.Finish();

        device.Queue.Submit(encoder);
        RhiConformance.Clean(device);
        device.Queue.Submit(encoder);

        RhiConformance.Reported(device, ValidationError.EncoderAlreadySubmitted);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void An_unfinished_encoder_cannot_be_submitted()
    {
        var device = RhiConformance.NewDevice();
        var encoder = device.CreateCommandEncoder("unfinished");

        device.Queue.Submit(encoder);

        RhiConformance.Reported(device, ValidationError.EncoderNotFinished);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Recording_into_a_finished_encoder_is_reported()
    {
        var rig = Rig.Create(RhiConformance.NewDevice());
        var encoder = rig.Device.CreateCommandEncoder();
        encoder.Finish();

        encoder.BeginRenderPass(Gpu.PassTo(rig.Target));
        encoder.BeginComputePass();
        encoder.CopyBufferToBuffer(rig.Vertices, 0, rig.Vertices, 64, 32);
        encoder.Finish();

        RhiConformance.Reported(
            rig.Device,
            ValidationError.EncoderFinished,
            ValidationError.EncoderFinished,
            ValidationError.EncoderFinished,
            ValidationError.EncoderFinished);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void An_open_pass_blocks_other_passes_copies_and_finishing()
    {
        var rig = Rig.Create(RhiConformance.NewDevice());
        var encoder = rig.Device.CreateCommandEncoder();
        encoder.BeginRenderPass(Gpu.PassTo(rig.Target));

        encoder.BeginComputePass();
        encoder.CopyBufferToBuffer(rig.Vertices, 0, rig.Vertices, 64, 32);
        encoder.Finish();

        RhiConformance.Reported(rig.Device, ValidationError.PassOpen, ValidationError.PassOpen, ValidationError.PassOpen);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void A_pass_encoder_is_dead_once_its_pass_has_ended()
    {
        var rig = Rig.Create(RhiConformance.NewDevice());
        var encoder = rig.Device.CreateCommandEncoder();
        var pass = encoder.BeginRenderPass(Gpu.PassTo(rig.Target));
        pass.End();
        RhiConformance.Clean(rig.Device);

        pass.SetPipeline(rig.Pipeline);
        pass.Draw(3);
        pass.End();

        RhiConformance.Reported(rig.Device, ValidationError.PassEnded, ValidationError.PassEnded, ValidationError.PassEnded);
        encoder.BeginComputePass().End();
        RhiConformance.Clean(rig.Device);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void An_invalid_command_poisons_the_encoder_so_it_cannot_be_submitted()
    {
        var rig = Rig.Create(RhiConformance.NewDevice());
        var encoder = rig.Device.CreateCommandEncoder("poisoned");
        var pass = encoder.BeginRenderPass(Gpu.PassTo(rig.Target));
        pass.Draw(3);
        pass.End();
        encoder.Finish();

        rig.Device.Queue.Submit(encoder);

        RhiConformance.Reported(rig.Device, ValidationError.PipelineNotSet, ValidationError.EncoderInvalid);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void A_resource_destroyed_after_recording_is_still_valid_for_the_recorded_work()
    {
        var rig = Rig.Create(RhiConformance.NewDevice());
        var encoder = rig.Device.CreateCommandEncoder();
        var pass = encoder.BeginRenderPass(Gpu.PassTo(rig.Target));
        pass.SetPipeline(rig.Pipeline);
        pass.SetBindGroup(0, rig.Group);
        pass.SetVertexBuffer(0, rig.Vertices);
        pass.Draw(3);
        pass.End();
        encoder.Finish();

        rig.Device.Destroy(rig.Vertices);
        rig.Device.Queue.Submit(encoder);

        RhiConformance.Clean(rig.Device);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Render_pass_descriptors_are_validated_and_a_failed_pass_is_inert()
    {
        var device = RhiConformance.NewDevice();
        var color = Gpu.Texture(device, TextureUsage.RenderAttachment, TextureFormat.Rgba8Unorm, 16);
        var sampledOnly = Gpu.Texture(device, TextureUsage.TextureBinding, TextureFormat.Rgba8Unorm, 16);
        var depth = Gpu.Texture(device, TextureUsage.RenderAttachment, TextureFormat.Depth32Float, 16);
        var small = Gpu.Texture(device, TextureUsage.RenderAttachment, TextureFormat.Rgba8Unorm, 8);
        var encoder = device.CreateCommandEncoder();
        var attachment = new RenderPassColorAttachment(color, LoadOp.Clear, StoreOp.Store);

        encoder.BeginRenderPass(new RenderPassDescriptor([])).End();
        encoder.BeginRenderPass(new RenderPassDescriptor([attachment with { Texture = sampledOnly }])).End();
        encoder.BeginRenderPass(new RenderPassDescriptor([attachment with { Texture = depth }])).End();
        encoder.BeginRenderPass(new RenderPassDescriptor([attachment, attachment with { Texture = small }])).End();
        encoder.BeginRenderPass(new RenderPassDescriptor([attachment with { Texture = default }])).End();
        encoder.BeginRenderPass(new RenderPassDescriptor([attachment], new RenderPassDepthAttachment(color, LoadOp.Clear, StoreOp.Store))).End();
        encoder.BeginRenderPass(new RenderPassDescriptor([attachment, attachment, attachment, attachment, attachment, attachment, attachment, attachment, attachment])).End();

        RhiConformance.Reported(
            device,
            ValidationError.InvalidRenderPass,
            ValidationError.TextureUsageMismatch,
            ValidationError.InvalidRenderPass,
            ValidationError.InvalidRenderPass,
            ValidationError.NullHandle,
            ValidationError.InvalidRenderPass,
            ValidationError.InvalidRenderPass);

        encoder.BeginRenderPass(new RenderPassDescriptor([attachment], new RenderPassDepthAttachment(depth, LoadOp.Clear, StoreOp.Store))).End();
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void A_draw_or_dispatch_needs_a_pipeline()
    {
        var rig = Rig.Create(RhiConformance.NewDevice());
        var encoder = rig.Device.CreateCommandEncoder();
        var pass = encoder.BeginRenderPass(Gpu.PassTo(rig.Target));
        pass.Draw(3);
        pass.DrawIndexed(3);
        pass.End();
        var compute = encoder.BeginComputePass();
        compute.Dispatch(1);
        compute.End();

        RhiConformance.Reported(rig.Device, ValidationError.PipelineNotSet, ValidationError.PipelineNotSet, ValidationError.PipelineNotSet);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void The_pipelines_attachment_formats_must_match_the_pass()
    {
        var rig = Rig.Create(RhiConformance.NewDevice());
        var device = rig.Device;
        var bgra = Gpu.Texture(device, TextureUsage.RenderAttachment, TextureFormat.Bgra8Unorm);
        var depth = Gpu.Texture(device, TextureUsage.RenderAttachment, TextureFormat.Depth32Float);
        var encoder = device.CreateCommandEncoder();

        var wrongColor = encoder.BeginRenderPass(Gpu.PassTo(bgra));
        wrongColor.SetPipeline(rig.Pipeline);
        wrongColor.Draw(3);
        wrongColor.End();
        var extraDepth = encoder.BeginRenderPass(new RenderPassDescriptor(
            [new RenderPassColorAttachment(rig.Target, LoadOp.Clear, StoreOp.Store)],
            new RenderPassDepthAttachment(depth, LoadOp.Clear, StoreOp.Store)));
        extraDepth.SetPipeline(rig.Pipeline);
        extraDepth.End();

        RhiConformance.Reported(device, ValidationError.PipelineAttachmentMismatch, ValidationError.PipelineAttachmentMismatch);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Every_bind_group_slot_the_pipeline_layout_uses_must_be_set_and_compatible()
    {
        var rig = Rig.Create(RhiConformance.NewDevice());
        var device = rig.Device;
        var second = Gpu.Layout(device, new BindGroupLayoutEntry(1, ShaderStage.Fragment, BindingKind.StorageBuffer));
        var layout = Gpu.PipelineLayout(device, rig.Layout, second);
        var pipeline = Gpu.RenderPipeline(device, layout);
        var storage = Gpu.Buffer(device, 256, BufferUsage.Storage);
        var secondGroup = device.CreateBindGroup(new BindGroupDescriptor(second, [BindGroupEntry.ForBuffer(1, storage)]));
        var sameShapeAsFirst = Gpu.Layout(device, Gpu.Uniform(0));
        var interchangeable = device.CreateBindGroup(new BindGroupDescriptor(sameShapeAsFirst, [BindGroupEntry.ForBuffer(0, rig.Uniforms, 0, 256)]));
        RhiConformance.Clean(device);

        var encoder = device.CreateCommandEncoder();
        var pass = encoder.BeginRenderPass(Gpu.PassTo(rig.Target));
        pass.SetPipeline(pipeline);
        pass.SetVertexBuffer(0, rig.Vertices);
        pass.Draw(3);
        pass.SetBindGroup(0, rig.Group);
        pass.Draw(3);
        pass.SetBindGroup(1, rig.Group);
        pass.Draw(3);
        RhiConformance.Reported(device, ValidationError.BindGroupNotSet, ValidationError.BindGroupNotSet, ValidationError.BindGroupIncompatibleWithPipeline);

        pass.SetBindGroup(1, secondGroup);
        pass.Draw(3);
        pass.SetBindGroup(0, interchangeable);
        pass.Draw(3);
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Bind_group_indices_are_bounded_by_the_limit_and_the_pipeline_layout()
    {
        var rig = Rig.Create(RhiConformance.NewDevice());
        var encoder = rig.Device.CreateCommandEncoder();
        var pass = encoder.BeginRenderPass(Gpu.PassTo(rig.Target));

        pass.SetBindGroup(rig.Device.Limits.MaxBindGroups, rig.Group);
        pass.SetPipeline(rig.Pipeline);
        pass.SetBindGroup(1, rig.Group);

        RhiConformance.Reported(rig.Device, ValidationError.BindGroupIndexOutOfRange, ValidationError.BindGroupIndexOutOfRange);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Dynamic_offsets_must_match_the_layout_and_its_alignment_and_stay_in_the_buffer()
    {
        var rig = Rig.Create(RhiConformance.NewDevice(), dynamic: true);
        var encoder = rig.Device.CreateCommandEncoder();
        var pass = encoder.BeginRenderPass(Gpu.PassTo(rig.Target));

        pass.SetBindGroup(0, rig.Group);
        pass.SetBindGroup(0, rig.Group, [0u, 0u]);
        pass.SetBindGroup(0, rig.Group, [100u]);
        pass.SetBindGroup(0, rig.Group, [1024u]);
        RhiConformance.Reported(
            rig.Device,
            ValidationError.DynamicOffsetCountMismatch,
            ValidationError.DynamicOffsetCountMismatch,
            ValidationError.DynamicOffsetMisaligned,
            ValidationError.BindingOutOfBounds);

        pass.SetBindGroup(0, rig.Group, [0u]);
        pass.SetBindGroup(0, rig.Group, [768u]);
        RhiConformance.Clean(rig.Device);

        var plain = Rig.Create(RhiConformance.NewDevice());
        var plainPass = plain.Device.CreateCommandEncoder().BeginRenderPass(Gpu.PassTo(plain.Target));
        plainPass.SetBindGroup(0, plain.Group, [0u]);
        RhiConformance.Reported(plain.Device, ValidationError.DynamicOffsetCountMismatch);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Vertex_buffers_must_fit_their_slots_usage_and_the_draw()
    {
        var rig = Rig.Create(RhiConformance.NewDevice());
        var device = rig.Device;
        var uniformOnly = Gpu.Buffer(device, 256, BufferUsage.Uniform);
        var encoder = device.CreateCommandEncoder();
        var pass = encoder.BeginRenderPass(Gpu.PassTo(rig.Target));
        pass.SetPipeline(rig.Pipeline);
        pass.SetBindGroup(0, rig.Group);

        pass.SetVertexBuffer(device.Limits.MaxVertexBuffers, rig.Vertices);
        pass.SetVertexBuffer(0, uniformOnly);
        pass.SetVertexBuffer(0, rig.Vertices, 512);
        RhiConformance.Reported(device, ValidationError.VertexBufferSlotOutOfRange, ValidationError.BufferUsageMismatch, ValidationError.BufferOutOfBounds);

        pass.Draw(3);
        RhiConformance.Reported(device, ValidationError.VertexBufferNotSet);

        pass.SetVertexBuffer(0, rig.Vertices);
        pass.Draw(16);
        pass.Draw(17);
        RhiConformance.Reported(device, ValidationError.BufferOutOfBounds);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Indexed_draws_need_an_index_buffer_that_holds_the_indices()
    {
        var rig = Rig.Create(RhiConformance.NewDevice());
        var device = rig.Device;
        var indices = Gpu.Buffer(device, 64, BufferUsage.Index);
        var encoder = device.CreateCommandEncoder();
        var pass = encoder.BeginRenderPass(Gpu.PassTo(rig.Target));
        pass.SetPipeline(rig.Pipeline);
        pass.SetBindGroup(0, rig.Group);
        pass.SetVertexBuffer(0, rig.Vertices);

        pass.DrawIndexed(3);
        pass.SetIndexBuffer(rig.Vertices, IndexFormat.Uint16);
        RhiConformance.Reported(device, ValidationError.IndexBufferNotSet, ValidationError.BufferUsageMismatch);

        pass.SetIndexBuffer(indices, IndexFormat.Uint16);
        pass.DrawIndexed(32);
        pass.DrawIndexed(33);
        pass.DrawIndexed(30, firstIndex: 3);
        RhiConformance.Reported(device, ValidationError.IndexBufferNotSet, ValidationError.IndexBufferNotSet);

        pass.SetIndexBuffer(indices, IndexFormat.Uint32);
        pass.DrawIndexed(16);
        pass.DrawIndexed(17);
        RhiConformance.Reported(device, ValidationError.IndexBufferNotSet);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Compute_dispatches_are_validated()
    {
        var rig = Rig.Create(RhiConformance.NewDevice());
        var device = rig.Device;
        var pipeline = Gpu.ComputePipeline(device, rig.PipelineLayout);
        var encoder = device.CreateCommandEncoder();
        var pass = encoder.BeginComputePass("compute");

        pass.SetPipeline(pipeline);
        pass.Dispatch(1);
        pass.SetBindGroup(0, rig.Group);
        pass.Dispatch(device.Limits.MaxComputeWorkgroupsPerDimension + 1);
        pass.Dispatch(device.Limits.MaxComputeWorkgroupsPerDimension, 1, device.Limits.MaxComputeWorkgroupsPerDimension);
        pass.Dispatch(1, 1, device.Limits.MaxComputeWorkgroupsPerDimension + 1);

        RhiConformance.Reported(device, ValidationError.BindGroupNotSet, ValidationError.DispatchTooLarge, ValidationError.DispatchTooLarge);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Buffer_copies_are_validated()
    {
        var rig = Rig.Create(RhiConformance.NewDevice());
        var device = rig.Device;
        var source = Gpu.Buffer(device, 64, BufferUsage.CopySrc | BufferUsage.CopyDst);
        var target = Gpu.Buffer(device, 64, BufferUsage.CopyDst);
        var encoder = device.CreateCommandEncoder();

        encoder.CopyBufferToBuffer(source, 0, target, 0, 64);
        RhiConformance.Clean(device);

        encoder.CopyBufferToBuffer(target, 0, source, 0, 16);
        encoder.CopyBufferToBuffer(source, 0, rig.Uniforms, 0, 16);
        encoder.CopyBufferToBuffer(source, 2, target, 0, 16);
        encoder.CopyBufferToBuffer(source, 0, target, 0, 18);
        encoder.CopyBufferToBuffer(source, 32, target, 0, 64);
        encoder.CopyBufferToBuffer(source, 0, target, 60, 8);
        encoder.CopyBufferToBuffer(source, 0, source, 8, 16);

        RhiConformance.Reported(
            device,
            ValidationError.BufferUsageMismatch,
            ValidationError.BufferUsageMismatch,
            ValidationError.CopyRangeInvalid,
            ValidationError.CopyRangeInvalid,
            ValidationError.BufferOutOfBounds,
            ValidationError.BufferOutOfBounds,
            ValidationError.CopyRangeInvalid);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Null_stale_and_destroyed_handles_in_commands_are_reported_by_name()
    {
        var rig = Rig.Create(RhiConformance.NewDevice());
        var device = rig.Device;
        var doomed = Gpu.Buffer(device);
        var doomedGroup = device.CreateBindGroup(new BindGroupDescriptor(rig.Layout, [BindGroupEntry.ForBuffer(0, rig.Uniforms, 0, 256)]));
        device.Destroy(doomed);
        device.Destroy(doomedGroup);
        var encoder = device.CreateCommandEncoder();
        var pass = encoder.BeginRenderPass(Gpu.PassTo(rig.Target));

        pass.SetPipeline(default(RenderPipelineHandle));
        pass.SetBindGroup(0, doomedGroup);
        pass.SetVertexBuffer(0, doomed);

        RhiConformance.Reported(device, ValidationError.NullHandle, ValidationError.UseAfterDestroy, ValidationError.UseAfterDestroy);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void With_validation_off_commands_are_forwarded_unchecked()
    {
        var rig = Rig.Create(RhiConformance.NewDevice(new DeviceOptions { Validation = false }));
        var encoder = rig.Device.CreateCommandEncoder();
        var pass = encoder.BeginRenderPass(Gpu.PassTo(rig.Target));
        // With validation off the Device checks nothing and forwards each command, so these are valid ones: a Backend that executes them (a GPU) rejects an
        // invalid command by itself, and it needs a pipeline to be ready before it is used, which only the validating Device waits for. Neither is what this Case is about.
        pass.End();
        encoder.Finish();

        rig.Device.Queue.Submit(encoder);
        rig.Device.EndFrame();

        RhiConformance.Clean(rig.Device);
    }

    /// <summary>A Device with one of each thing the encoder Cases bind: a render target, a uniform bind group and a pipeline over it.</summary>
    private sealed class Rig
    {
        private Rig(Device device)
        {
            Device = device;
        }

        public Device Device { get; }

        public TextureHandle Target { get; private set; }

        public BufferHandle Uniforms { get; private set; }

        public BufferHandle Vertices { get; private set; }

        public BindGroupLayoutHandle Layout { get; private set; }

        public PipelineLayoutHandle PipelineLayout { get; private set; }

        public BindGroupHandle Group { get; private set; }

        public RenderPipelineHandle Pipeline { get; private set; }

        public static Rig Create(Device device, bool dynamic = false)
        {
            var rig = new Rig(device)
            {
                Target = Gpu.Texture(device, TextureUsage.RenderAttachment, TextureFormat.Rgba8Unorm),
                Uniforms = Gpu.Buffer(device, 1024, BufferUsage.Uniform),
                Vertices = Gpu.Buffer(device, 256, BufferUsage.Vertex | BufferUsage.CopySrc | BufferUsage.CopyDst),
            };
            rig.Layout = Gpu.Layout(device, Gpu.Uniform(0, dynamic));
            rig.PipelineLayout = Gpu.PipelineLayout(device, rig.Layout);
            rig.Group = device.CreateBindGroup(new BindGroupDescriptor(rig.Layout, [BindGroupEntry.ForBuffer(0, rig.Uniforms, 0, 256)]));
            rig.Pipeline = Gpu.RenderPipeline(device, rig.PipelineLayout);
            RhiConformance.Clean(device);
            return rig;
        }
    }
}

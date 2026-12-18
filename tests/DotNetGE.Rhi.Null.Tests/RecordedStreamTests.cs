using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Conformance.Rhi;
using DotNetGE.Rhi.CommandStream;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Rhi.Null.Tests;

/// <summary>What the null Backend records (ADR 0021): the Frame's Command Stream, asserted on after decoding.</summary>
[TestClass]
public sealed class RecordedStreamTests
{
    private static (Device Device, NullBackend Backend) NewDevice(NullBackendOptions? options = null, DeviceOptions? deviceOptions = null)
    {
        var backend = new NullBackend(options);
        return (DeviceFactory.Create(backend, deviceOptions), backend);
    }

    private static TextureHandle Target(Device device) =>
        device.CreateTexture(new TextureDescriptor(16, 16, TextureFormat.Rgba8Unorm, TextureUsage.RenderAttachment));

    private static RenderPassDescriptor PassTo(TextureHandle target, string? label = null) =>
        new([new RenderPassColorAttachment(target, LoadOp.Clear, StoreOp.Store)], Label: label);

    [TestMethod]
    public void A_frame_holds_the_queue_segment_then_each_encoder_segment_in_submission_order()
    {
        var (device, backend) = NewDevice();
        var target = Target(device);
        var buffer = device.CreateBuffer(new BufferDescriptor(64, BufferUsage.CopyDst));
        var first = device.CreateCommandEncoder("first");
        first.BeginRenderPass(PassTo(target, "pass-one")).End();
        first.Finish();
        var second = device.CreateCommandEncoder("second");
        second.BeginRenderPass(PassTo(target, "pass-two")).End();
        second.Finish();

        device.Queue.Submit([first, second]);
        device.Queue.WriteBuffer(buffer, 0, new byte[8]);
        device.EndFrame();

        var frame = backend.LastFrame;
        CollectionAssert.AreEqual(
            new[] { "CreateTexture", "CreateBuffer", "WriteBuffer", "BeginRenderPass", "EndRenderPass", "BeginRenderPass", "EndRenderPass" },
            frame.Names.ToArray(),
            frame.Dump());
        var labels = frame.Of(Opcode.BeginRenderPass).Select(c => c.Utf8("label")).ToArray();
        CollectionAssert.AreEqual(new[] { "pass-one", "pass-two" }, labels);
        Assert.AreEqual(2, backend.SubmittedEncoderCount);
        Assert.AreEqual(0UL, frame.Index);
    }

    [TestMethod]
    public void Each_frame_starts_a_fresh_stream()
    {
        var (device, backend) = NewDevice();
        device.CreateBuffer(new BufferDescriptor(16, BufferUsage.CopyDst));
        device.EndFrame();
        device.EndFrame();

        Assert.AreEqual(2, backend.Frames.Count);
        Assert.AreEqual(1, backend.Frames[0].Commands.Count);
        Assert.AreEqual(0, backend.Frames[1].Commands.Count);
        Assert.AreEqual(1UL, backend.Frames[1].Index);
    }

    [TestMethod]
    public void The_recorded_stream_is_the_wire_form_and_decodes_from_its_raw_bytes()
    {
        var (device, backend) = NewDevice();
        device.CreateBuffer(new BufferDescriptor(256, BufferUsage.Vertex | BufferUsage.CopyDst, "vertices"));
        device.EndFrame();

        var raw = backend.LastFrame.Stream;
        var decoded = CommandStreamReader.Decode(raw.Span);

        Assert.AreEqual(0, raw.Length % 4, "records are 4-byte aligned");
        Assert.AreEqual(1, decoded.Count);
        Assert.AreEqual("CreateBuffer", decoded[0].Name);
        Assert.AreEqual(256UL, decoded[0].U64("size"));
        Assert.AreEqual("vertices", decoded[0].Utf8("label"));
        Assert.AreEqual((uint)(BufferUsage.Vertex | BufferUsage.CopyDst), decoded[0].U32("usage"));
    }

    [TestMethod]
    public void A_destroyed_resource_is_destroyed_in_the_backend_only_after_the_frames_in_flight_window()
    {
        var (device, backend) = NewDevice();
        var buffer = device.CreateBuffer(new BufferDescriptor(16, BufferUsage.CopyDst));
        device.Destroy(buffer);

        device.EndFrame();
        device.EndFrame();
        device.EndFrame();

        Assert.AreEqual(0, backend.Frames[0].Of(Opcode.DestroyBuffer).Count);
        Assert.AreEqual(0, backend.Frames[1].Of(Opcode.DestroyBuffer).Count);
        var destroys = backend.Frames[2].Of(Opcode.DestroyBuffer);
        Assert.AreEqual(1, destroys.Count);
        Assert.AreEqual(buffer.Value, destroys[0].U64("buffer"));
    }

    [TestMethod]
    public void A_draw_and_its_bindings_are_recorded_with_their_arguments()
    {
        var (device, backend) = NewDevice();
        var target = Target(device);
        var layout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor([new BindGroupLayoutEntry(0, ShaderStage.Vertex, BindingKind.UniformBuffer, HasDynamicOffset: true)]));
        var pipelineLayout = device.CreatePipelineLayout(new PipelineLayoutDescriptor([layout]));
        var uniforms = device.CreateBuffer(new BufferDescriptor(1024, BufferUsage.Uniform));
        var group = device.CreateBindGroup(new BindGroupDescriptor(layout, [BindGroupEntry.ForBuffer(0, uniforms, 0, 256)]));
        var shader = device.CreateShaderModule(new ShaderModuleDescriptor(ShaderFormat.Wgsl, new byte[] { 1, 2, 3, 4 }));
        var pipeline = device.CreateRenderPipeline(new RenderPipelineDescriptor(pipelineLayout, new ProgrammableStage(shader, "vs"))
        {
            Fragment = new ProgrammableStage(shader, "fs"),
            ColorFormats = [TextureFormat.Rgba8Unorm],
        });
        var encoder = device.CreateCommandEncoder();
        var pass = encoder.BeginRenderPass(PassTo(target));
        pass.SetPipeline(pipeline);
        pass.SetBindGroup(0, group, [512u]);
        pass.Draw(3, 2, 1, 4);
        pass.End();
        encoder.Finish();

        device.Queue.Submit(encoder);
        device.EndFrame();

        Assert.AreEqual(0, device.TakeDiagnostics().Count);
        var frame = backend.LastFrame;
        var draw = frame.Of(Opcode.Draw).Single();
        Assert.AreEqual(3u, draw.U32("vertexCount"));
        Assert.AreEqual(2u, draw.U32("instanceCount"));
        Assert.AreEqual(1u, draw.U32("firstVertex"));
        Assert.AreEqual(4u, draw.U32("firstInstance"));
        var bind = frame.Of(Opcode.SetBindGroup).Single();
        Assert.AreEqual(0u, bind.U32("index"));
        Assert.AreEqual(group.Value, bind.U64("group"));
        CollectionAssert.AreEqual(new[] { 512u }, bind.U32Array("dynamicOffsets").ToArray());
        Assert.AreEqual(pipeline.Value, frame.Of(Opcode.SetPipeline).Single().U64("pipeline"));
        var order = frame.Names.SkipWhile(n => n != "BeginRenderPass").ToArray();
        CollectionAssert.AreEqual(new[] { "BeginRenderPass", "SetPipeline", "SetBindGroup", "Draw", "EndRenderPass" }, order, frame.Dump());
    }

    [TestMethod]
    public void An_instanced_indexed_draw_is_recorded_with_its_instance_count_and_first_instance()
    {
        var (device, backend) = NewDevice();
        var target = Target(device);
        var pipelineLayout = device.CreatePipelineLayout(new PipelineLayoutDescriptor([]));
        var shader = device.CreateShaderModule(new ShaderModuleDescriptor(ShaderFormat.Wgsl, new byte[] { 1, 2, 3, 4 }));
        var pipeline = device.CreateRenderPipeline(new RenderPipelineDescriptor(pipelineLayout, new ProgrammableStage(shader, "vs"))
        {
            Fragment = new ProgrammableStage(shader, "fs"),
            ColorFormats = [TextureFormat.Rgba8Unorm],
        });
        var indices = device.CreateBuffer(new BufferDescriptor(256, BufferUsage.Index));
        var encoder = device.CreateCommandEncoder();
        var pass = encoder.BeginRenderPass(PassTo(target));
        pass.SetPipeline(pipeline);
        pass.SetIndexBuffer(indices, IndexFormat.Uint16);
        pass.DrawIndexed(6, 10000, 3, -2, 7);
        pass.DrawIndexed(6);
        pass.End();
        encoder.Finish();

        device.Queue.Submit(encoder);
        device.EndFrame();

        Assert.AreEqual(0, device.TakeDiagnostics().Count);
        var draws = backend.LastFrame.Of(Opcode.DrawIndexed);
        Assert.AreEqual(2, draws.Count);
        Assert.AreEqual(6u, draws[0].U32("indexCount"));
        Assert.AreEqual(10000u, draws[0].U32("instanceCount"));
        Assert.AreEqual(3u, draws[0].U32("firstIndex"));
        Assert.AreEqual(unchecked((uint)-2), draws[0].U32("baseVertex"));
        Assert.AreEqual(7u, draws[0].U32("firstInstance"));
        Assert.AreEqual(1u, draws[1].U32("instanceCount"), "an unspecified instance count is one instance");
        Assert.AreEqual(0u, draws[1].U32("firstInstance"));
    }

    [TestMethod]
    public void A_pipelines_blend_mode_is_recorded_and_defaults_to_opaque()
    {
        var (device, backend) = NewDevice();
        var pipelineLayout = device.CreatePipelineLayout(new PipelineLayoutDescriptor([]));
        var shader = device.CreateShaderModule(new ShaderModuleDescriptor(ShaderFormat.Wgsl, new byte[] { 1, 2, 3, 4 }));
        foreach (var mode in new[] { BlendMode.Opaque, BlendMode.Alpha, BlendMode.Premultiplied, BlendMode.Additive })
        {
            device.CreateRenderPipeline(new RenderPipelineDescriptor(pipelineLayout, new ProgrammableStage(shader, "vs"))
            {
                Fragment = new ProgrammableStage(shader, "fs"),
                ColorFormats = [TextureFormat.Rgba8Unorm],
                Blend = mode,
            });
        }

        device.CreateRenderPipeline(new RenderPipelineDescriptor(pipelineLayout, new ProgrammableStage(shader, "vs"))
        {
            Fragment = new ProgrammableStage(shader, "fs"),
            ColorFormats = [TextureFormat.Rgba8Unorm],
        });
        device.EndFrame();

        var blends = backend.LastFrame.Of(Opcode.CreateRenderPipeline).Select(c => c.U32("blend")).ToArray();
        CollectionAssert.AreEqual(new[] { 0u, 1u, 2u, 3u, 0u }, blends, backend.LastFrame.Dump());
    }

    [TestMethod]
    public void A_pipelines_render_state_is_recorded_and_defaults_to_no_culling_counterclockwise_and_writing_depth()
    {
        var (device, backend) = NewDevice();
        var pipelineLayout = device.CreatePipelineLayout(new PipelineLayoutDescriptor([]));
        var shader = device.CreateShaderModule(new ShaderModuleDescriptor(ShaderFormat.Wgsl, new byte[] { 1, 2, 3, 4 }));
        device.CreateRenderPipeline(new RenderPipelineDescriptor(pipelineLayout, new ProgrammableStage(shader, "vs"))
        {
            Fragment = new ProgrammableStage(shader, "fs"),
            ColorFormats = [TextureFormat.Rgba8Unorm],
            DepthFormat = TextureFormat.Depth32Float,
            CullMode = CullMode.Back,
            FrontFace = FrontFace.Clockwise,
            DepthWriteEnabled = false,
            DepthBias = new DepthBias(-3, 1.5f, 0.25f),
        });
        device.CreateRenderPipeline(new RenderPipelineDescriptor(pipelineLayout, new ProgrammableStage(shader, "vs"))
        {
            Fragment = new ProgrammableStage(shader, "fs"),
            ColorFormats = [TextureFormat.Rgba8Unorm],
        });
        device.EndFrame();

        var pipelines = backend.LastFrame.Of(Opcode.CreateRenderPipeline).ToArray();
        Assert.AreEqual(2, pipelines.Length, backend.LastFrame.Dump());
        Assert.AreEqual(2u, pipelines[0].U32("cullMode"), "back culling is 2");
        Assert.AreEqual(1u, pipelines[0].U32("frontFace"), "clockwise is 1");
        Assert.AreEqual(0u, pipelines[0].U32("depthWrite"));
        Assert.AreEqual(unchecked((uint)-3), pipelines[0].U32("depthBias"), "a signed bias travels as its two's-complement word");
        Assert.AreEqual(1.5f, pipelines[0].F32("depthBiasSlopeScale"));
        Assert.AreEqual(0.25f, pipelines[0].F32("depthBiasClamp"));
        Assert.AreEqual(0u, pipelines[1].U32("cullMode"), "the default is no culling");
        Assert.AreEqual(0u, pipelines[1].U32("frontFace"), "the default front face is counterclockwise");
        Assert.AreEqual(1u, pipelines[1].U32("depthWrite"), "the default is to write depth");
        Assert.AreEqual(0u, pipelines[1].U32("depthBias"));
        Assert.AreEqual(0f, pipelines[1].F32("depthBiasSlopeScale"));
        Assert.AreEqual(0f, pipelines[1].F32("depthBiasClamp"));
    }

    [TestMethod]
    public void A_large_queue_write_is_split_into_records_that_reassemble_to_the_data()
    {
        var (device, backend) = NewDevice();
        var buffer = device.CreateBuffer(new BufferDescriptor(1 << 20, BufferUsage.CopyDst));
        var data = new byte[600_000];
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = (byte)((i * 31) + (i >> 8));
        }

        device.Queue.WriteBuffer(buffer, 4096, data);
        device.EndFrame();

        var writes = backend.LastFrame.Of(Opcode.WriteBuffer);
        Assert.IsTrue(writes.Count > 1, "the write exceeds one record");
        var rebuilt = new List<byte>();
        var expectedOffset = 4096UL;
        foreach (var write in writes)
        {
            Assert.AreEqual(buffer.Value, write.U64("buffer"));
            Assert.AreEqual(expectedOffset, write.U64("offset"));
            var chunk = write.Bytes("data").ToArray();
            rebuilt.AddRange(chunk);
            expectedOffset += (ulong)chunk.Length;
        }

        CollectionAssert.AreEqual(data, rebuilt.ToArray());
    }

    [TestMethod]
    public void A_rejected_call_is_reported_and_never_reaches_the_stream()
    {
        var (device, backend) = NewDevice();

        var buffer = device.CreateBuffer(new BufferDescriptor(0, BufferUsage.CopyDst));
        device.Queue.WriteBuffer(default, 0, new byte[4]);
        device.EndFrame();

        Assert.IsTrue(buffer.IsNull);
        Assert.AreEqual(0, backend.LastFrame.Commands.Count);
        CollectionAssert.AreEqual(
            new[] { "InvalidBufferDescriptor", "NullHandle" },
            device.TakeDiagnostics().Select(d => d.Name).ToArray());
    }

    [TestMethod]
    public void An_invalid_encoder_is_dropped_so_none_of_its_commands_are_recorded()
    {
        var (device, backend) = NewDevice();
        var target = Target(device);
        var encoder = device.CreateCommandEncoder("bad");
        var pass = encoder.BeginRenderPass(PassTo(target));
        pass.Draw(3);
        pass.End();
        encoder.Finish();

        device.Queue.Submit(encoder);
        device.EndFrame();

        CollectionAssert.AreEqual(new[] { "CreateTexture" }, backend.LastFrame.Names.ToArray(), backend.LastFrame.Dump());
        Assert.AreEqual(0, backend.SubmittedEncoderCount);
        CollectionAssert.AreEqual(new[] { "PipelineNotSet", "EncoderInvalid" }, device.TakeDiagnostics().Select(d => d.Name).ToArray());
    }

    [TestMethod]
    public void Using_a_pipeline_that_is_still_being_created_is_a_named_error_until_it_is_ready()
    {
        var (device, backend) = NewDevice(new NullBackendOptions { PipelineReadyDelayFrames = 1 });
        var target = Target(device);
        var pipelineLayout = device.CreatePipelineLayout(new PipelineLayoutDescriptor([]));
        var shader = device.CreateShaderModule(new ShaderModuleDescriptor(ShaderFormat.Wgsl, new byte[] { 1, 2, 3, 4 }));
        var pipeline = device.CreateRenderPipeline(new RenderPipelineDescriptor(pipelineLayout, new ProgrammableStage(shader, "vs"))
        {
            Fragment = new ProgrammableStage(shader, "fs"),
            ColorFormats = [TextureFormat.Rgba8Unorm],
        });

        var pending = device.CreateCommandEncoder();
        var pendingPass = pending.BeginRenderPass(PassTo(target));
        pendingPass.SetPipeline(pipeline);
        pendingPass.Draw(3);
        pendingPass.End();
        CollectionAssert.AreEqual(new[] { "PipelineNotReady" }, device.TakeDiagnostics().Select(d => d.Name).ToArray());

        device.EndFrame();
        var ready = device.CreateCommandEncoder();
        var readyPass = ready.BeginRenderPass(PassTo(target));
        readyPass.SetPipeline(pipeline);
        readyPass.Draw(3);
        readyPass.End();
        ready.Finish();
        device.Queue.Submit(ready);
        device.EndFrame();

        Assert.AreEqual(0, device.TakeDiagnostics().Count);
        Assert.AreEqual(1, backend.LastFrame.Of(Opcode.Draw).Count);
    }

    [TestMethod]
    public void The_Device_says_whether_a_pipeline_is_ready_yet_and_a_handle_that_is_not_a_pipeline_is_not()
    {
        var (device, _) = NewDevice(new NullBackendOptions { PipelineReadyDelayFrames = 1 });
        var pipelineLayout = device.CreatePipelineLayout(new PipelineLayoutDescriptor([]));
        var shader = device.CreateShaderModule(new ShaderModuleDescriptor(ShaderFormat.Wgsl, new byte[] { 1, 2, 3, 4 }));
        var render = device.CreateRenderPipeline(new RenderPipelineDescriptor(pipelineLayout, new ProgrammableStage(shader, "vs"))
        {
            Fragment = new ProgrammableStage(shader, "fs"),
            ColorFormats = [TextureFormat.Rgba8Unorm],
        });
        var compute = device.CreateComputePipeline(new ComputePipelineDescriptor(pipelineLayout, new ProgrammableStage(shader, "cs")));

        Assert.IsFalse(device.IsPipelineReady(render));
        Assert.IsFalse(device.IsPipelineReady(compute));
        device.EndFrame();
        Assert.IsTrue(device.IsPipelineReady(render));
        Assert.IsTrue(device.IsPipelineReady(compute));
        Assert.IsFalse(device.IsPipelineReady(default(RenderPipelineHandle)));
        Assert.IsFalse(device.IsPipelineReady(default(ComputePipelineHandle)));
        device.Destroy(render);
        Assert.IsFalse(device.IsPipelineReady(render), "a destroyed pipeline is not ready to be used");
    }

    [TestMethod]
    public void The_null_backend_advertises_only_the_api_semantics_tag_plus_its_features()
    {
        var plain = new NullBackend();
        var featured = new NullBackend(new NullBackendOptions { Features = ["timestamp-query"] });

        CollectionAssert.AreEqual(new[] { RhiCapabilities.ApiSemantics }, RhiConformance.CapabilitiesFor(plain.Capabilities).ToArray());
        CollectionAssert.AreEqual(
            new[] { RhiCapabilities.ApiSemantics, "rhi.feature.timestamp-query" },
            RhiConformance.CapabilitiesFor(featured.Capabilities).ToArray());
        Assert.IsFalse(plain.Capabilities.ExecutesGpuWork);
    }

    [TestMethod]
    public void A_backend_that_executes_gpu_work_also_earns_the_result_tag()
    {
        var capabilities = new BackendCapabilities(Limits.Baseline, [], ExecutesGpuWork: true);

        CollectionAssert.AreEqual(
            new[] { RhiCapabilities.ApiSemantics, RhiCapabilities.Results },
            RhiConformance.CapabilitiesFor(capabilities).ToArray());
    }

    [TestMethod]
    public void A_buffer_readback_is_recorded_after_the_frames_encoders_and_completes_when_the_frame_ends()
    {
        var (device, backend) = NewDevice();
        var buffer = device.CreateBuffer(new BufferDescriptor(64, BufferUsage.CopySrc | BufferUsage.CopyDst));
        var encoder = device.CreateCommandEncoder();
        encoder.Finish();

        var readback = device.Queue.ReadBuffer(buffer, 16, 8);
        device.Queue.Submit(encoder);

        Assert.IsFalse(readback.IsComplete);
        Assert.ThrowsExactly<InvalidOperationException>(() => _ = readback.Data);
        device.EndFrame();

        Assert.IsTrue(readback.IsComplete);
        Assert.AreEqual(8, readback.Data.Length);
        var record = backend.LastFrame.Of(Opcode.ReadBuffer).Single();
        Assert.AreEqual(buffer.Value, record.U64("buffer"));
        Assert.AreEqual(16UL, record.U64("offset"));
        Assert.AreEqual(8UL, record.U64("size"));
        Assert.AreEqual("ReadBuffer", backend.LastFrame.Names[^1]);
    }

    [TestMethod]
    public void A_texture_readback_is_tightly_packed_rows_of_one_mip_level()
    {
        var (device, backend) = NewDevice();
        var texture = device.CreateTexture(new TextureDescriptor(8, 4, TextureFormat.Rgba16Float, TextureUsage.CopySrc | TextureUsage.CopyDst, MipLevelCount: 2));

        var readback = device.Queue.ReadTexture(texture, 1);
        device.EndFrame();

        Assert.AreEqual(4 * 2 * 8, readback.Data.Length);
        Assert.AreEqual(1U, backend.LastFrame.Of(Opcode.ReadTexture).Single().U32("mipLevel"));
    }

    [TestMethod]
    public void A_readback_of_a_buffer_without_copy_src_is_reported_and_never_completes()
    {
        var (device, backend) = NewDevice();
        var buffer = device.CreateBuffer(new BufferDescriptor(64, BufferUsage.CopyDst));

        var readback = device.Queue.ReadBuffer(buffer, 0, 8);
        device.EndFrame();

        CollectionAssert.AreEqual(new[] { "BufferUsageMismatch" }, device.TakeDiagnostics().Select(d => d.Name).ToArray());
        Assert.IsTrue(readback.IsFailed);
        Assert.AreEqual(0, backend.LastFrame.Of(Opcode.ReadBuffer).Count);
    }

    [TestMethod]
    public void A_shader_module_in_a_format_the_backend_does_not_consume_is_rejected_by_name()
    {
        var (device, backend) = NewDevice(new NullBackendOptions { ShaderFormat = ShaderFormat.SpirV });

        var wrong = device.CreateShaderModule(new ShaderModuleDescriptor(ShaderFormat.Wgsl, new byte[] { 1, 2, 3, 4 }));
        var right = device.CreateShaderModule(new ShaderModuleDescriptor(ShaderFormat.SpirV, new byte[] { 3, 2, 35, 7 }));

        Assert.IsTrue(wrong.IsNull);
        Assert.IsFalse(right.IsNull);
        Assert.AreEqual(ShaderFormat.SpirV, device.ShaderFormat);
        CollectionAssert.AreEqual(new[] { "InvalidShaderModule" }, device.TakeDiagnostics().Select(d => d.Name).ToArray());
        device.EndFrame();
        Assert.AreEqual(1, backend.LastFrame.Of(Opcode.CreateShaderModule).Count);
    }

    [TestMethod]
    public void A_spirv_blob_without_the_spirv_magic_or_a_whole_number_of_words_is_rejected_by_name()
    {
        var (device, _) = NewDevice(new NullBackendOptions { ShaderFormat = ShaderFormat.SpirV });

        var notSpirv = device.CreateShaderModule(new ShaderModuleDescriptor(ShaderFormat.SpirV, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }));
        var ragged = device.CreateShaderModule(new ShaderModuleDescriptor(ShaderFormat.SpirV, new byte[] { 3, 2, 35, 7, 0, 0 }));
        var valid = device.CreateShaderModule(new ShaderModuleDescriptor(ShaderFormat.SpirV, new byte[] { 3, 2, 35, 7, 0, 0, 1, 0 }));

        Assert.IsTrue(notSpirv.IsNull);
        Assert.IsTrue(ragged.IsNull);
        Assert.IsFalse(valid.IsNull);
        CollectionAssert.AreEqual(new[] { "InvalidShaderModule", "InvalidShaderModule" }, device.TakeDiagnostics().Select(d => d.Name).ToArray());
    }

    [TestMethod]
    public void A_backend_without_a_swapchain_cannot_present_and_says_so()
    {
        var (device, _) = NewDevice();

        Assert.IsFalse(device.CanPresent);
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => device.AcquireBackbuffer());
        StringAssert.Contains(error.Message, "Null");
        Assert.ThrowsExactly<InvalidOperationException>(() => device.ConfigureSurface(null));
    }

    [TestMethod]
    public void Validation_off_still_records_everything_the_caller_asked_for()
    {
        var (device, backend) = NewDevice(deviceOptions: new DeviceOptions { Validation = false });
        var target = Target(device);
        var encoder = device.CreateCommandEncoder();
        var pass = encoder.BeginRenderPass(PassTo(target));
        pass.Draw(3);
        pass.End();
        encoder.Finish();

        device.Queue.Submit(encoder);
        device.EndFrame();

        CollectionAssert.AreEqual(new[] { "CreateTexture", "BeginRenderPass", "Draw", "EndRenderPass" }, backend.LastFrame.Names.ToArray(), backend.LastFrame.Dump());
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Rhi.CommandStream;
using DotNetGE.Rhi.WebGpu;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Rhi.WebGpu.Tests;

/// <summary>The browser Backend against a fake executor: what it sends, in what order, and how it reads the executor's answers (ADR 0021).</summary>
[TestClass]
public sealed class WebGpuBackendTests
{
    private static (Device Device, WebGpuBackend Backend, FakeExecutor Executor) New(WebGpuBackendOptions? options = null, bool canBlock = false)
    {
        var executor = new FakeExecutor { CanBlock = canBlock };
        var backend = new WebGpuBackend(executor, options);
        return (DeviceFactory.Create(backend), backend, executor);
    }

    private static string[] Names(byte[] stream) => CommandStreamReader.Decode(stream).Select(c => c.Name).ToArray();

    private static RenderPipelineHandle NewRenderPipeline(Device device)
    {
        var module = device.CreateShaderModule(new ShaderModuleDescriptor(ShaderFormat.Wgsl, new byte[] { 1, 2, 3 }));
        var layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor([]));
        return device.CreateRenderPipeline(new RenderPipelineDescriptor(layout, new ProgrammableStage(module, "vs"))
        {
            Fragment = new ProgrammableStage(module, "fs"),
            ColorFormats = [TextureFormat.Rgba8Unorm],
        });
    }

    [TestMethod]
    public void A_frame_is_one_execute_call_holding_the_queue_segment_then_each_encoder_then_EndFrame()
    {
        var (device, _, executor) = New();
        var target = device.CreateTexture(new TextureDescriptor(8, 8, TextureFormat.Rgba8Unorm, TextureUsage.RenderAttachment));
        var encoder = device.CreateCommandEncoder("one");
        encoder.BeginRenderPass(new RenderPassDescriptor([new RenderPassColorAttachment(target, LoadOp.Clear, StoreOp.Store)], Label: "pass")).End();
        encoder.Finish();
        device.Queue.Submit([encoder]);
        var buffer = device.CreateBuffer(new BufferDescriptor(16, BufferUsage.CopyDst));
        device.Queue.WriteBuffer(buffer, 0, new byte[4]);

        device.EndFrame();

        Assert.AreEqual(1, executor.Calls.Count, "one JS call per Frame");
        CollectionAssert.AreEqual(
            new[] { "CreateTexture", "CreateBuffer", "WriteBuffer", "BeginRenderPass", "EndRenderPass", "EndFrame" },
            Names(executor.Calls[0].Stream));
        Assert.AreEqual(0, executor.Calls[0].Arena.Length);
        var last = CommandStreamReader.Decode(executor.Calls[0].Stream)[^1];
        Assert.AreEqual(0UL, last.U64("frame"));
    }

    [TestMethod]
    public void A_large_write_goes_through_the_arena_and_the_stream_only_points_at_it()
    {
        var (device, _, executor) = New(new WebGpuBackendOptions { ArenaThresholdBytes = 64 });
        var buffer = device.CreateBuffer(new BufferDescriptor(4096, BufferUsage.CopyDst));
        var payload = Enumerable.Range(0, 1000).Select(i => (byte)i).ToArray();
        device.Queue.WriteBuffer(buffer, 8, payload);
        device.Queue.WriteBuffer(buffer, 2000, new byte[8]);

        device.EndFrame();

        var (stream, arena) = executor.Calls[0];
        var commands = CommandStreamReader.Decode(stream);
        CollectionAssert.AreEqual(new[] { "CreateBuffer", "WriteBufferArena", "WriteBuffer", "EndFrame" }, commands.Select(c => c.Name).ToArray());
        var pointer = commands[1];
        Assert.AreEqual(8UL, pointer.U64("offset"));
        Assert.AreEqual(1000UL, pointer.U64("size"));
        CollectionAssert.AreEqual(payload, arena.AsSpan((int)pointer.U64("arenaOffset"), 1000).ToArray());
        Assert.AreEqual(8, commands[2].Bytes("data").Length, "a small write stays inline");
    }

    [TestMethod]
    public void The_arena_starts_empty_every_frame()
    {
        var (device, _, executor) = New(new WebGpuBackendOptions { ArenaThresholdBytes = 8 });
        var buffer = device.CreateBuffer(new BufferDescriptor(256, BufferUsage.CopyDst));
        device.Queue.WriteBuffer(buffer, 0, new byte[64]);
        device.EndFrame();
        device.EndFrame();

        Assert.AreEqual(64, executor.Calls[0].Arena.Length);
        Assert.AreEqual(0, executor.Calls[1].Arena.Length);
    }

    [TestMethod]
    public void A_pipeline_is_not_ready_until_its_completion_record_is_drained()
    {
        var (device, backend, executor) = New();
        var pipeline = NewRenderPipeline(device);
        Assert.IsFalse(backend.IsPipelineReady(pipeline), "asynchronous creation: not ready at once");
        device.EndFrame();
        Assert.IsFalse(backend.IsPipelineReady(pipeline), "sent, but the browser has not answered");

        executor.Complete(Records.PipelineReady(PipelineKind.Render, GpuHandle.Slot(pipeline.Value)));

        Assert.IsTrue(backend.IsPipelineReady(pipeline));
    }

    [TestMethod]
    public void A_pipeline_ready_record_for_another_slot_changes_nothing()
    {
        var (device, backend, executor) = New();
        var pipeline = NewRenderPipeline(device);
        executor.Complete(Records.PipelineReady(PipelineKind.Compute, GpuHandle.Slot(pipeline.Value)));
        executor.Complete(Records.PipelineReady(PipelineKind.Render, GpuHandle.Slot(pipeline.Value) + 100));

        Assert.IsFalse(backend.IsPipelineReady(pipeline));
    }

    [TestMethod]
    public void A_failed_pipeline_stops_being_pending_and_its_message_is_kept()
    {
        var (device, backend, executor) = New();
        var pipeline = NewRenderPipeline(device);
        executor.Complete(Records.PipelineFailed(PipelineKind.Render, GpuHandle.Slot(pipeline.Value), "entry point not found"));

        Assert.IsTrue(backend.IsPipelineReady(pipeline), "resolved, so a Frame is not held up forever");
        StringAssert.Contains(backend.Errors.Single(), "entry point not found");
    }

    [TestMethod]
    public void A_synchronous_backend_sends_the_create_record_early_and_waits_for_the_pipeline()
    {
        var (device, backend, executor) = New(new WebGpuBackendOptions { Synchronous = true }, canBlock: true);
        executor.OnExecute = commands =>
        {
            foreach (var command in commands.Where(c => c.Name == "CreateRenderPipeline"))
            {
                executor.Complete(Records.PipelineReady(PipelineKind.Render, GpuHandle.Slot(command.U64("pipeline"))));
            }
        };
        var pipeline = NewRenderPipeline(device);

        Assert.IsTrue(backend.IsPipelineReady(pipeline));
        Assert.AreEqual(1, executor.Calls.Count, "flushed before the Frame ended");
        Assert.IsTrue(Names(executor.Calls[0].Stream).Contains("CreateRenderPipeline"));
        Assert.IsFalse(Names(executor.Calls[0].Stream).Contains("EndFrame"), "an early flush is not a Frame");
    }

    [TestMethod]
    public void Frame_done_records_advance_the_completed_frame_count()
    {
        var (device, backend, executor) = New();
        device.EndFrame();
        device.EndFrame();
        Assert.AreEqual(0UL, backend.CompletedFrameCount);

        executor.Complete(Records.FrameDone(0));
        device.EndFrame();
        Assert.AreEqual(1UL, backend.CompletedFrameCount);

        executor.Complete(Records.FrameDone(1));
        executor.Complete(Records.FrameDone(2));
        device.EndFrame();
        Assert.AreEqual(3UL, backend.CompletedFrameCount);
    }

    [TestMethod]
    public void A_synchronous_backend_waits_for_the_frame_to_finish()
    {
        var (device, backend, executor) = New(new WebGpuBackendOptions { Synchronous = true }, canBlock: true);
        executor.OnExecute = commands =>
        {
            foreach (var command in commands.Where(c => c.Name == "EndFrame"))
            {
                executor.Complete(Records.FrameDone(command.U64("frame")));
            }
        };

        device.EndFrame();

        Assert.AreEqual(1UL, backend.CompletedFrameCount);
    }

    [TestMethod]
    public void A_readback_is_recorded_after_the_frames_encoders_and_completes_when_the_executor_answers()
    {
        var (device, _, executor) = New(new WebGpuBackendOptions { Synchronous = true }, canBlock: true);
        var buffer = device.CreateBuffer(new BufferDescriptor(16, BufferUsage.CopySrc | BufferUsage.CopyDst));
        var encoder = device.CreateCommandEncoder();
        encoder.Finish();
        executor.OnExecute = commands =>
        {
            foreach (var command in commands.Where(c => c.Name == "ReadBuffer"))
            {
                executor.Complete(Records.Readback(command.U32("requestId"), [9, 8, 7, 6, 5, 4, 3, 2]));
            }
        };

        var readback = device.Queue.ReadBuffer(buffer, 4, 8);
        device.Queue.Submit([encoder]);
        Assert.IsFalse(readback.IsComplete, "never at the call");
        device.EndFrame();

        Assert.IsTrue(readback.IsComplete);
        CollectionAssert.AreEqual(new byte[] { 9, 8, 7, 6, 5, 4, 3, 2 }, readback.Data.ToArray());
        var records = CommandStreamReader.Decode(executor.Calls[^1].Stream);
        CollectionAssert.AreEqual(new[] { "CreateBuffer", "ReadBuffer", "EndFrame" }, records.Select(c => c.Name).ToArray());
        Assert.AreEqual(4UL, records[1].U64("offset"));
        Assert.AreEqual(8UL, records[1].U64("size"));
    }

    [TestMethod]
    public void A_texture_readback_names_its_mip_level_and_byte_count_and_ids_are_distinct()
    {
        var (device, _, executor) = New();
        var texture = device.CreateTexture(new TextureDescriptor(8, 4, TextureFormat.Rgba8Unorm, TextureUsage.CopySrc, MipLevelCount: 2));
        var buffer = device.CreateBuffer(new BufferDescriptor(16, BufferUsage.CopySrc));

        _ = device.Queue.ReadTexture(texture, 1);
        _ = device.Queue.ReadBuffer(buffer, 0, 16);
        device.EndFrame();

        var reads = CommandStreamReader.Decode(executor.Calls[^1].Stream).Where(c => c.Name.StartsWith("Read", StringComparison.Ordinal)).ToArray();
        Assert.AreEqual(1U, reads[0].U32("mipLevel"));
        Assert.AreEqual(4UL * 2 * 4, reads[0].U64("size"));
        Assert.AreNotEqual(reads[0].U32("requestId"), reads[1].U32("requestId"));
    }

    [TestMethod]
    public void A_readback_without_an_answer_stays_pending_and_completes_in_a_later_frame()
    {
        var (device, _, executor) = New();
        var buffer = device.CreateBuffer(new BufferDescriptor(16, BufferUsage.CopySrc));
        var readback = device.Queue.ReadBuffer(buffer, 0, 4);
        device.EndFrame();
        var requestId = CommandStreamReader.Decode(executor.Calls[^1].Stream).Single(c => c.Name == "ReadBuffer").U32("requestId");
        Assert.IsFalse(readback.IsComplete);
        Assert.IsFalse(readback.IsFailed);

        executor.Complete(Records.Readback(requestId, [1, 2, 3, 4]));
        device.EndFrame();

        Assert.IsTrue(readback.IsComplete);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4 }, readback.Data.ToArray());
    }

    [TestMethod]
    public void An_empty_answer_fails_the_readback_and_so_does_a_lost_device()
    {
        var (device, _, executor) = New();
        var buffer = device.CreateBuffer(new BufferDescriptor(16, BufferUsage.CopySrc));
        var first = device.Queue.ReadBuffer(buffer, 0, 4);
        var second = device.Queue.ReadBuffer(buffer, 4, 4);
        device.EndFrame();
        var ids = CommandStreamReader.Decode(executor.Calls[^1].Stream).Where(c => c.Name == "ReadBuffer").Select(c => c.U32("requestId")).ToArray();

        executor.Complete(Records.Readback(ids[0], []));
        executor.Complete(Records.DeviceLost("destroyed", "gone"));
        device.EndFrame();

        Assert.IsTrue(first.IsFailed);
        Assert.IsTrue(second.IsFailed);
    }

    [TestMethod]
    public void A_synchronous_backend_cannot_wait_on_an_executor_that_cannot_block()
    {
        var (device, _, _) = New(new WebGpuBackendOptions { Synchronous = true });
        Assert.ThrowsExactly<NotSupportedException>(() => device.EndFrame());
    }

    [TestMethod]
    public void A_completion_record_larger_than_the_drain_buffer_is_taken_after_asking_for_more_room()
    {
        var (device, _, executor) = New(new WebGpuBackendOptions { Synchronous = true }, canBlock: true);
        var buffer = device.CreateBuffer(new BufferDescriptor(100_000, BufferUsage.CopySrc));
        var big = Enumerable.Range(0, 100_000).Select(i => (byte)(i * 7)).ToArray();
        executor.OnExecute = commands =>
        {
            foreach (var command in commands.Where(c => c.Name == "ReadBuffer"))
            {
                executor.Complete(Records.Readback(command.U32("requestId"), big));
            }
        };

        var readback = device.Queue.ReadBuffer(buffer, 0, 100_000);
        device.EndFrame();

        CollectionAssert.AreEqual(big, readback.Data.ToArray());
        Assert.IsTrue(executor.SizeRequests > 0);
    }

    [TestMethod]
    public void Errors_and_a_lost_device_are_surfaced()
    {
        var (device, backend, executor) = New();
        executor.Complete(Records.Error("Validation: buffer too small"));
        executor.Complete(Records.DeviceLost("destroyed", "the GPU process crashed"));
        device.EndFrame();

        Assert.AreEqual(2, backend.Errors.Count);
        StringAssert.Contains(backend.Errors[0], "buffer too small");
        Assert.AreEqual("destroyed", backend.DeviceLostReason);
    }

    [TestMethod]
    public void The_backend_advertises_that_it_executes_gpu_work_and_the_features_it_was_given()
    {
        var (_, backend, _) = New(new WebGpuBackendOptions { Features = ["timestamp-query"] });
        Assert.IsTrue(backend.Capabilities.ExecutesGpuWork);
        CollectionAssert.AreEqual(new[] { "timestamp-query" }, backend.Capabilities.Features.ToArray());
    }
}

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Rhi.D3D12.Tests;

/// <summary>
/// CPU-GPU pacing on the Direct3D 12 Backend (showcase-demos ticket 11). A wait for a Frame the GPU has not finished must block on the fence, so it returns the moment the GPU is
/// done. It used to poll with <c>Thread.Sleep(1)</c>, which on the default Windows timer resolution oversleeps by up to 15.6 ms and showed as a p95/p99 tail of about 15 ms in the frame-time harness.
/// </summary>
[TestClass]
public sealed class FencePacingTests
{
    private const ulong CopySize = 32ul << 20;

    /// <summary>Submits a Frame of <paramref name="copies"/> large buffer copies, which the GPU needs a few milliseconds or more to run.</summary>
    private static void SubmitHeavyFrame(Device device, BufferHandle source, BufferHandle destination, int copies)
    {
        var encoder = device.CreateCommandEncoder("pacing");
        for (var i = 0; i < copies; i++)
        {
            encoder.CopyBufferToBuffer(source, 0, destination, 0, CopySize);
        }

        encoder.Finish();
        device.Queue.Submit(encoder);
        device.EndFrame();
    }

    [TestMethod]
    public void Waiting_for_a_Frame_the_GPU_has_not_finished_blocks_on_the_fence_instead_of_sleeping_in_timer_ticks()
    {
        using var backend = D3D12BackendSetup.CreateBackend();
        // No spin: the wait goes straight to the fence, so the Case does not race a 200-poll spin against the GPU (on a loaded machine each poll yields for a long time, the GPU finishes first, the wait never blocks and the counter stays 0).
        backend.SpinsBeforeBlocking = 0;
        var device = DeviceFactory.Create(backend);
        var source = device.CreateBuffer(new BufferDescriptor(CopySize, BufferUsage.CopySrc | BufferUsage.CopyDst, "pacing source"));
        var destination = device.CreateBuffer(new BufferDescriptor(CopySize, BufferUsage.CopySrc | BufferUsage.CopyDst, "pacing destination"));

        for (var i = 0; i < 12; i++)
        {
            SubmitHeavyFrame(device, source, destination, copies: 24);
            device.WaitIdle();
        }

        Assert.AreEqual(backend.CompletedFrameCount, device.FrameIndex, "every Frame finished");
        // FenceBlockedWaits counts only waits that found the fence still unsignalled and then blocked on it in the kernel, so a GPU that had already finished does not count, and a wait that polls
        // with Thread.Sleep(1) does not count either. With the spin at 0 and a 24 x 32 MB copy per Frame, the first poll after the submit finds the GPU still busy. This pins the mechanism (no timer-tick
        // sleeps); a wall-clock bound would be flaky, which is why the Case does not measure the latency.
        Assert.IsTrue(backend.FenceBlockedWaits > 0, "a wait for an unfinished Frame blocked on the fence; it polled with sleeps instead");
        Assert.AreEqual(0, device.TakeDiagnostics().Count);
    }

    [TestMethod]
    public void A_wait_for_a_fence_value_the_GPU_never_signals_gives_up_with_an_error_instead_of_hanging()
    {
        using var backend = D3D12BackendSetup.CreateBackend();
        backend.SpinsBeforeBlocking = 0;
        backend.FenceWaitTimeout = TimeSpan.FromMilliseconds(100);

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => backend.WaitFenceValueForTest(1ul << 40));

        StringAssert.Contains(error.Message, "did not finish a Frame");
        Assert.AreEqual(1, backend.FenceBlockedWaits, "it gave up in the kernel wait, not in a poll");
    }
}
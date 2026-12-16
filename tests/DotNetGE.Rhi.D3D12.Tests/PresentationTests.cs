using System;
using DotNetGE.Bindings.D3D12;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Rhi.D3D12.Tests;

/// <summary>Presentation to a real (hidden) Win32 window and recovery from surface loss (ADR 0033). Inconclusive off Windows and without a Direct3D 12 adapter.</summary>
[TestClass]
public sealed class PresentationTests
{
    private static D3D12Backend CreateBackend()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The presentation tests drive a Win32 window.");
        }

        return D3D12BackendSetup.CreateBackend();
    }

    /// <summary>Acquires this Frame's backbuffer, clears it to <paramref name="color"/> and ends the Frame. Returns the readback of the backbuffer's pixels.</summary>
    private static Readback ClearBackbufferAndEndFrame(Device device, Color color)
    {
        var backbuffer = device.AcquireBackbuffer();
        Assert.IsFalse(backbuffer.IsNull, "a configured surface yields a backbuffer");
        var encoder = device.CreateCommandEncoder();
        encoder.BeginRenderPass(new RenderPassDescriptor([new RenderPassColorAttachment(backbuffer, LoadOp.Clear, StoreOp.Store, color)])).End();
        encoder.Finish();
        device.Queue.Submit(encoder);
        var pixels = device.Queue.ReadTexture(backbuffer);
        device.EndFrame();
        return pixels;
    }

    private static void EndEmptyFrame(Device device)
    {
        Assert.IsTrue(device.AcquireBackbuffer().IsNull, "without a surface there is no backbuffer");
        device.EndFrame();
    }

    [TestMethod]
    public void A_cleared_backbuffer_holds_the_clear_color_in_the_surface_format()
    {
        using var backend = CreateBackend();
        using var window = new HiddenWindow();
        var device = DeviceFactory.Create(backend);

        Assert.AreEqual(SurfaceStatus.Ready, device.ConfigureSurface(window.Target(generation: 1)));
        var pixels = ClearBackbufferAndEndFrame(device, new Color(1, 0, 0, 1));
        device.WaitIdle();

        Assert.IsTrue(pixels.IsComplete);
        Assert.AreEqual(64 * 64 * 4, pixels.Data.Length);
        // Opaque red, one texel, in the order the surface format stores it.
        byte[] expected = backend.SurfaceFormat switch
        {
            TextureFormat.Bgra8Unorm => [0, 0, 255, 255],
            TextureFormat.Rgba8Unorm => [255, 0, 0, 255],
            _ => throw new AssertFailedException($"Unexpected surface format {backend.SurfaceFormat}."),
        };
        CollectionAssert.AreEqual(expected, pixels.Data.Span[..4].ToArray());
        CollectionAssert.AreEqual(expected, pixels.Data.Span[^4..].ToArray());
        Assert.AreEqual(0, device.TakeDiagnostics().Count);
    }

    [TestMethod]
    public void A_zero_size_surface_drops_presentation_and_a_new_generation_recovers_it()
    {
        using var backend = CreateBackend();
        using var window = new HiddenWindow();
        var device = DeviceFactory.Create(backend);
        Assert.AreEqual(SurfaceStatus.Ready, device.ConfigureSurface(window.Target(generation: 1)));
        ClearBackbufferAndEndFrame(device, new Color(0, 1, 0, 1));

        // The OS surface is gone (a mobile layer backgrounded, a minimised window): the in-flight Frame drains and Frames go on without presenting.
        Assert.AreEqual(SurfaceStatus.Unavailable, device.ConfigureSurface(window.Target(generation: 1, width: 0, height: 0)));
        Assert.AreEqual(1UL, backend.CompletedFrameCount, "the Frame in flight finished before the swapchain went");
        EndEmptyFrame(device);
        EndEmptyFrame(device);

        // A new Surface generation makes a new swapchain on the same window.
        Assert.AreEqual(SurfaceStatus.Ready, device.ConfigureSurface(window.Target(generation: 2)));
        var pixels = ClearBackbufferAndEndFrame(device, new Color(0, 0, 1, 1));
        device.WaitIdle();
        Assert.IsTrue(pixels.IsComplete);
        CollectionAssert.AreEqual(new byte[] { 255, 0, 0, 255 }, pixels.Data.Span[..4].ToArray());
        Assert.AreEqual(0, device.TakeDiagnostics().Count);
    }

    [TestMethod]
    public void A_surface_lost_at_present_is_recoverable_and_never_fatal()
    {
        using var backend = CreateBackend();
        using var window = new HiddenWindow();
        var device = DeviceFactory.Create(backend);
        Assert.AreEqual(SurfaceStatus.Ready, device.ConfigureSurface(window.Target(generation: 1)));

        backend.Faults.FailNextPresent(DxgiError.InvalidCall);
        ClearBackbufferAndEndFrame(device, new Color(1, 1, 0, 1));

        // The Frame ended without throwing; with the OS surface gone no further backbuffer can be had until the layer reports a new generation.
        EndEmptyFrame(device);
        Assert.AreEqual(SurfaceStatus.Ready, device.ConfigureSurface(window.Target(generation: 2)));
        var pixels = ClearBackbufferAndEndFrame(device, new Color(1, 0, 1, 1));
        device.WaitIdle();
        Assert.IsTrue(pixels.IsComplete);
        Assert.AreEqual(0, device.TakeDiagnostics().Count);
    }

    [TestMethod]
    public void A_window_destroyed_under_the_swapchain_is_surface_loss_and_a_new_window_recovers()
    {
        using var backend = CreateBackend();
        var device = DeviceFactory.Create(backend);
        using var recovered = new HiddenWindow();
        using (var window = new HiddenWindow())
        {
            Assert.AreEqual(SurfaceStatus.Ready, device.ConfigureSurface(window.Target(generation: 1)));
            ClearBackbufferAndEndFrame(device, new Color(1, 0, 0, 1));
            window.Destroy();

            // Whatever the driver says about presenting to a dead window, it is never fatal: Frames keep ending and the layer's next generation (a new window) presents again.
            for (var frame = 0; frame < 3; frame++)
            {
                if (device.AcquireBackbuffer().IsNull)
                {
                    device.EndFrame();
                    continue;
                }

                var encoder = device.CreateCommandEncoder();
                encoder.Finish();
                device.Queue.Submit(encoder);
                device.EndFrame();
            }
        }

        Assert.AreEqual(SurfaceStatus.Ready, device.ConfigureSurface(recovered.Target(generation: 2)));
        var pixels = ClearBackbufferAndEndFrame(device, new Color(0, 1, 0, 1));
        device.WaitIdle();
        Assert.IsTrue(pixels.IsComplete);
        CollectionAssert.AreEqual(new byte[] { 0, 255, 0, 255 }, pixels.Data.Span[..4].ToArray());
        Assert.AreEqual(0, device.TakeDiagnostics().Count);
    }

    [TestMethod]
    public void A_new_size_on_the_same_generation_remakes_only_the_swapchain()
    {
        using var backend = CreateBackend();
        using var window = new HiddenWindow();
        var device = DeviceFactory.Create(backend);
        Assert.AreEqual(SurfaceStatus.Ready, device.ConfigureSurface(window.Target(generation: 1)));
        ClearBackbufferAndEndFrame(device, new Color(1, 0, 0, 1));

        // The window grows as the user drags it; the backbuffer follows what the Surface reports, in both directions.
        window.Resize(160, 96);
        Assert.AreEqual(SurfaceStatus.Ready, device.ConfigureSurface(window.Target(generation: 1, width: 160, height: 96)));
        var grown = ClearBackbufferAndEndFrame(device, new Color(0, 0, 1, 1));
        device.WaitIdle();
        Assert.AreEqual(160 * 96 * 4, grown.Data.Length);
        CollectionAssert.AreEqual(new byte[] { 255, 0, 0, 255 }, grown.Data.Span[^4..].ToArray());

        window.Resize(48, 32);
        Assert.AreEqual(SurfaceStatus.Ready, device.ConfigureSurface(window.Target(generation: 1, width: 48, height: 32)));
        var shrunk = ClearBackbufferAndEndFrame(device, new Color(0, 1, 0, 1));
        device.WaitIdle();
        Assert.AreEqual(48 * 32 * 4, shrunk.Data.Length);
        Assert.AreEqual(0, device.TakeDiagnostics().Count);
    }

    [TestMethod]
    public void Configuring_the_same_target_again_keeps_the_swapchain_and_frames_in_flight()
    {
        using var backend = CreateBackend();
        using var window = new HiddenWindow();
        var device = DeviceFactory.Create(backend);
        Assert.AreEqual(SurfaceStatus.Ready, device.ConfigureSurface(window.Target(generation: 1)));
        ClearBackbufferAndEndFrame(device, new Color(1, 0, 0, 1));

        Assert.AreEqual(SurfaceStatus.Ready, device.ConfigureSurface(window.Target(generation: 1)));
        var pixels = ClearBackbufferAndEndFrame(device, new Color(1, 0, 0, 1));
        device.WaitIdle();
        Assert.IsTrue(pixels.IsComplete);
        Assert.AreEqual(2UL, backend.CompletedFrameCount);
    }

    [TestMethod]
    public void Many_frames_present_in_a_row_and_complete()
    {
        using var backend = CreateBackend();
        using var window = new HiddenWindow();
        var device = DeviceFactory.Create(backend);
        Assert.AreEqual(SurfaceStatus.Ready, device.ConfigureSurface(window.Target(generation: 1)));

        for (var frame = 0; frame < 20; frame++)
        {
            ClearBackbufferAndEndFrame(device, new Color(frame / 20f, 0, 0, 1));
        }

        device.WaitIdle();
        Assert.AreEqual(20UL, backend.CompletedFrameCount);
        Assert.AreEqual(0, device.TakeDiagnostics().Count);
    }
}

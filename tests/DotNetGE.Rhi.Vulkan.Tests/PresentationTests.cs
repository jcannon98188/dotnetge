using System;
using DotNetGE.Bindings.Vulkan;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Rhi.Vulkan.Tests;

/// <summary>Presentation to a real (hidden) Win32 window and recovery from surface loss (ADR 0033). Inconclusive off Windows and without a Vulkan adapter.</summary>
[TestClass]
public sealed class PresentationTests
{
    private static VulkanBackend CreateBackend()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The presentation tests drive a Win32 window.");
        }

        var backend = VulkanBackendSetup.CreateBackend();
        if (!backend.CanPresentToWindow)
        {
            backend.Dispose();
            Assert.Inconclusive("The Vulkan adapter cannot present to a window.");
        }

        return backend;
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
            TextureFormat.Bgra8Unorm or TextureFormat.Bgra8UnormSrgb => [0, 0, 255, 255],
            TextureFormat.Rgba8Unorm or TextureFormat.Rgba8UnormSrgb => [255, 0, 0, 255],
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

        // The OS surface is gone (a mobile layer backgrounded): the in-flight Frame drains and Frames go on without presenting.
        Assert.AreEqual(SurfaceStatus.Unavailable, device.ConfigureSurface(window.Target(generation: 1, width: 0, height: 0)));
        Assert.AreEqual(1UL, backend.CompletedFrameCount, "the Frame in flight finished before the swapchain went");
        EndEmptyFrame(device);
        EndEmptyFrame(device);

        // A new Surface generation makes a new surface and swapchain.
        Assert.AreEqual(SurfaceStatus.Ready, device.ConfigureSurface(window.Target(generation: 2)));
        var pixels = ClearBackbufferAndEndFrame(device, new Color(0, 0, 1, 1));
        device.WaitIdle();
        Assert.IsTrue(pixels.IsComplete);
        Assert.AreEqual(4, pixels.Data.Span[..4].Length);
        Assert.AreEqual(255, pixels.Data.Span[3]);
        Assert.AreEqual(0, device.TakeDiagnostics().Count);
    }

    [TestMethod]
    public void A_surface_lost_at_present_is_recoverable_and_never_fatal()
    {
        using var backend = CreateBackend();
        using var window = new HiddenWindow();
        var device = DeviceFactory.Create(backend);
        Assert.AreEqual(SurfaceStatus.Ready, device.ConfigureSurface(window.Target(generation: 1)));

        backend.Faults.FailNextPresent(VkResult.VK_ERROR_SURFACE_LOST_KHR);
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
    public void A_surface_lost_at_acquire_leaves_the_frame_without_a_backbuffer()
    {
        using var backend = CreateBackend();
        using var window = new HiddenWindow();
        var device = DeviceFactory.Create(backend);
        Assert.AreEqual(SurfaceStatus.Ready, device.ConfigureSurface(window.Target(generation: 1)));

        backend.Faults.FailNextAcquire(VkResult.VK_ERROR_SURFACE_LOST_KHR);
        EndEmptyFrame(device);

        Assert.AreEqual(SurfaceStatus.Ready, device.ConfigureSurface(window.Target(generation: 2)));
        ClearBackbufferAndEndFrame(device, new Color(0, 1, 1, 1));
        device.WaitIdle();
        Assert.AreEqual(0, device.TakeDiagnostics().Count);
    }

    [TestMethod]
    public void An_out_of_date_swapchain_is_remade_on_the_same_surface()
    {
        using var backend = CreateBackend();
        using var window = new HiddenWindow();
        var device = DeviceFactory.Create(backend);
        Assert.AreEqual(SurfaceStatus.Ready, device.ConfigureSurface(window.Target(generation: 1)));

        backend.Faults.FailNextPresent(VkResult.VK_ERROR_OUT_OF_DATE_KHR);
        ClearBackbufferAndEndFrame(device, new Color(1, 0, 0, 1));

        // No new generation is needed: the next Frame remakes the swapchain and presents again.
        var pixels = ClearBackbufferAndEndFrame(device, new Color(1, 0, 0, 1));
        device.WaitIdle();
        Assert.IsTrue(pixels.IsComplete);
        Assert.AreEqual(0, device.TakeDiagnostics().Count);
    }

    [TestMethod]
    public void A_new_size_on_the_same_generation_remakes_only_the_swapchain()
    {
        using var backend = CreateBackend();
        using var window = new HiddenWindow();
        var device = DeviceFactory.Create(backend);
        Assert.AreEqual(SurfaceStatus.Ready, device.ConfigureSurface(window.Target(generation: 1)));

        // The window itself stays 64 by 64; the swapchain follows what the surface reports.
        Assert.AreEqual(SurfaceStatus.Ready, device.ConfigureSurface(window.Target(generation: 1, width: 64, height: 64)));
        var pixels = ClearBackbufferAndEndFrame(device, new Color(1, 0, 0, 1));
        device.WaitIdle();
        Assert.AreEqual(64 * 64 * 4, pixels.Data.Length);
    }
}

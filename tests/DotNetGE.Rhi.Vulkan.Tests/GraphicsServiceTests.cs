using System;
using DotNetGE.Bindings.Vulkan;
using DotNetGE.Graphics;
using DotNetGE.Hosting;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Rhi.Vulkan.Tests;

/// <summary>
/// The Graphics Service on the Vulkan Backend presenting to a real (hidden) Win32 window (ADR 0008, ADR 0033): what a Frame draws reaches the swapchain image, and a Surface that is resized, minimised
/// or lost is recovered from, with the Frames in flight drained and the Khronos validation layer (when installed) and the Device's own checks silent. Inconclusive off Windows and without a
/// Vulkan adapter, like the other presentation tests.
/// </summary>
[TestClass]
public sealed class GraphicsServiceTests
{
    private static readonly Color Clear = new(0f, 1f, 0f, 1f);

    private static VulkanBackend CreateBackend()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The presentation tests drive a Win32 window.");
        }

        var backend = VulkanBackendSetup.CreateBackend(new VulkanBackendOptions { EnableValidation = true });
        if (!backend.CanPresentToWindow)
        {
            backend.Dispose();
            Assert.Inconclusive("The Vulkan adapter cannot present to a window.");
        }

        return backend;
    }

    private static FrameRequest Request(HiddenWindow window, int width = 64, int height = 64, uint generation = 1, LifecycleState lifecycle = LifecycleState.Active) =>
        new(TimeSpan.Zero, new SurfaceDescription(width, height, 1f, generation).WithWindow(new SurfaceWindow(SurfaceWindowKind.Win32, window.Instance, window.Handle)), lifecycle);

    /// <summary>One Frame through the Service: begins it, reads the backbuffer back (when there is one) after the Service submitted its encoders, and ends it.</summary>
    private static Readback? Frame(GraphicsService graphics, in FrameRequest request)
    {
        graphics.BeginRender(request);
        Readback? pixels = null;
        if (graphics.HasBackbuffer)
        {
            graphics.SubmitFinished();
            pixels = graphics.Device.Queue.ReadTexture(graphics.Backbuffer);
        }

        graphics.EndRender();
        return pixels;
    }

    /// <summary>Waits for the GPU, then checks the readback of a Frame: the size of the Surface, cleared by the Service.</summary>
    private static void AssertClear(Readback? pixels, GraphicsService graphics, VulkanBackend backend, uint width, uint height)
    {
        graphics.Device.WaitIdle();
        Assert.IsNotNull(pixels, "the Frame had a backbuffer");
        Assert.IsTrue(pixels.IsComplete);
        Assert.AreEqual((int)(width * height * 4), pixels.Data.Length, "the backbuffer is the size of the Surface");
        byte[] green = backend.SurfaceFormat is TextureFormat.Bgra8Unorm or TextureFormat.Rgba8Unorm or TextureFormat.Bgra8UnormSrgb or TextureFormat.Rgba8UnormSrgb ? [0, 255, 0, 255] : throw new AssertFailedException($"Unexpected surface format {backend.SurfaceFormat}.");
        CollectionAssert.AreEqual(green, pixels.Data.Span[..4].ToArray(), "the Service cleared the backbuffer");
    }

    [TestMethod]
    public void Frames_through_the_Service_present_to_the_window_and_the_backbuffer_is_the_Surface_size()
    {
        using var backend = CreateBackend();
        using var window = new HiddenWindow();
        using var graphics = new GraphicsService(DeviceFactory.Create(backend), new GraphicsOptions { ClearColor = Clear });

        Assert.AreEqual(backend.SurfaceFormat, graphics.BackbufferFormat, "Renderers are made for the format the swapchain has");
        for (var i = 0; i < 4; i++)
        {
            AssertClear(Frame(graphics, Request(window)), graphics, backend, 64, 64);
        }

        graphics.Device.WaitIdle();
        Assert.AreEqual(0, graphics.Device.TakeDiagnostics().Count);
    }

    [TestMethod]
    public void A_resized_window_gets_a_backbuffer_of_the_new_size()
    {
        using var backend = CreateBackend();
        using var window = new HiddenWindow();
        using var graphics = new GraphicsService(DeviceFactory.Create(backend), new GraphicsOptions { ClearColor = Clear });
        AssertClear(Frame(graphics, Request(window, 64, 64, 1)), graphics, backend, 64, 64);

        window.Resize(160, 90);
        AssertClear(Frame(graphics, Request(window, 160, 90, 2)), graphics, backend, 160, 90);
        AssertClear(Frame(graphics, Request(window, 160, 90, 2)), graphics, backend, 160, 90);
        window.Resize(32, 48);
        AssertClear(Frame(graphics, Request(window, 32, 48, 3)), graphics, backend, 32, 48);

        graphics.Device.WaitIdle();
        Assert.AreEqual(0, graphics.Device.TakeDiagnostics().Count);
    }

    [TestMethod]
    public void A_minimised_window_has_no_backbuffer_and_restoring_it_recovers_the_swapchain()
    {
        using var backend = CreateBackend();
        using var window = new HiddenWindow();
        using var graphics = new GraphicsService(DeviceFactory.Create(backend), new GraphicsOptions { ClearColor = Clear });
        AssertClear(Frame(graphics, Request(window, 64, 64, 1)), graphics, backend, 64, 64);

        // The desktop layer reports a minimised window as a Surface of zero size in a Hidden Frame.
        Assert.IsNull(Frame(graphics, Request(window, 0, 0, 2, LifecycleState.Hidden)), "nothing to draw into");
        Assert.IsFalse(graphics.HasBackbuffer);
        Assert.IsNull(Frame(graphics, Request(window, 0, 0, 2, LifecycleState.Hidden)));

        AssertClear(Frame(graphics, Request(window, 64, 64, 3)), graphics, backend, 64, 64);
        graphics.Device.WaitIdle();
        Assert.AreEqual(0, graphics.Device.TakeDiagnostics().Count);
    }

    [TestMethod]
    public void A_surface_lost_while_Frames_are_in_flight_drains_them_and_a_new_generation_recreates_the_surface()
    {
        using var backend = CreateBackend();
        using var window = new HiddenWindow();
        var device = DeviceFactory.Create(backend);
        using var graphics = new GraphicsService(device, new GraphicsOptions { ClearColor = Clear });
        for (var i = 0; i < device.FramesInFlight + 1; i++)
        {
            Frame(graphics, Request(window));
        }

        // The OS takes the surface away as the Frame is presented; the Frame ends without throwing.
        backend.Faults.FailNextPresent(VkResult.VK_ERROR_SURFACE_LOST_KHR);
        graphics.BeginRender(Request(window));
        graphics.EndRender();

        // Until the layer reports a new generation there is nothing to draw into; the Frames in flight finished before the swapchain went.
        graphics.BeginRender(Request(window));
        Assert.IsFalse(graphics.HasBackbuffer, "a lost surface gives no backbuffer");
        graphics.EndRender();

        AssertClear(Frame(graphics, Request(window, 64, 64, 2)), graphics, backend, 64, 64);
        graphics.Device.WaitIdle();
        Assert.AreEqual(device.FrameIndex, backend.CompletedFrameCount, "every Frame, including the ones in flight when the surface went, finished");
        Assert.AreEqual(0, device.TakeDiagnostics().Count, "no validation or Device diagnostic");
    }

    [TestMethod]
    public void A_Service_told_not_to_present_gives_a_Vulkan_Device_an_offscreen_backbuffer_of_the_requested_format_without_any_window()
    {
        using var backend = VulkanBackendSetup.CreateBackend(new VulkanBackendOptions { EnableValidation = true });
        var device = DeviceFactory.Create(backend);
        using var graphics = new GraphicsService(device, new GraphicsOptions { PresentToSurface = false, OffscreenFormat = TextureFormat.Rgba8UnormSrgb, ClearColor = Clear });

        Assert.AreEqual(TextureFormat.Rgba8UnormSrgb, graphics.BackbufferFormat, "Renderers are made for the offscreen format, not the swapchain's");
        graphics.BeginRender(new FrameRequest(TimeSpan.Zero, new SurfaceDescription(48, 32, 1f, 1)));
        Assert.IsTrue(graphics.HasBackbuffer);
        Assert.AreEqual(48u, graphics.BackbufferWidth);
        Assert.AreEqual(32u, graphics.BackbufferHeight);
        graphics.SubmitFinished();
        var pixels = device.Queue.ReadTexture(graphics.Backbuffer);
        graphics.EndRender();
        device.WaitIdle();

        Assert.IsTrue(pixels.IsComplete);
        Assert.AreEqual(48 * 32 * 4, pixels.Data.Length);
        CollectionAssert.AreEqual(new byte[] { 0, 255, 0, 255 }, pixels.Data.Span[..4].ToArray(), "the Service cleared the offscreen backbuffer");
        Assert.AreEqual(0, device.TakeDiagnostics().Count);
    }

    [TestMethod]
    public void A_final_Suspending_Frame_leaves_no_GPU_work_behind()
    {
        using var backend = CreateBackend();
        using var window = new HiddenWindow();
        var device = DeviceFactory.Create(backend);
        using var graphics = new GraphicsService(device, new GraphicsOptions { ClearColor = Clear });
        for (var i = 0; i < 3; i++)
        {
            Frame(graphics, Request(window));
        }

        Frame(graphics, Request(window, lifecycle: LifecycleState.Suspending));

        Assert.AreEqual(device.FrameIndex, backend.CompletedFrameCount, "every Frame finished before the Service returned");
        Assert.AreEqual(0, device.TakeDiagnostics().Count);
    }
}

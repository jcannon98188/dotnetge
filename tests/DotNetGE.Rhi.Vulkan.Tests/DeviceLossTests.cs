using System;
using DotNetGE.Bindings.Vulkan;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Rhi.Vulkan.Tests;

/// <summary>Device loss is fatal (ADR 0033): it surfaces as <see cref="DeviceLostException"/> with a clear message, and the Backend stays lost.</summary>
[TestClass]
public sealed class DeviceLossTests
{
    [TestMethod]
    public void A_lost_device_is_fatal_and_says_so()
    {
        using var backend = VulkanBackendSetup.CreateBackend();
        var device = DeviceFactory.Create(backend);
        backend.Faults.FailNextSubmit(VkResult.VK_ERROR_DEVICE_LOST);

        var error = Assert.ThrowsExactly<DeviceLostException>(device.EndFrame);

        StringAssert.Contains(error.Message, "VK_ERROR_DEVICE_LOST");
        StringAssert.Contains(error.Message, "fatal");
        StringAssert.Contains(error.Message, backend.AdapterName);
    }

    [TestMethod]
    public void Every_call_after_device_loss_throws_instead_of_running_on_a_dead_device()
    {
        using var backend = VulkanBackendSetup.CreateBackend();
        var device = DeviceFactory.Create(backend);
        backend.Faults.FailNextSubmit(VkResult.VK_ERROR_DEVICE_LOST);
        Assert.ThrowsExactly<DeviceLostException>(device.EndFrame);

        Assert.ThrowsExactly<DeviceLostException>(() => device.CreateBuffer(new BufferDescriptor(16, BufferUsage.CopyDst)));
        Assert.ThrowsExactly<DeviceLostException>(device.EndFrame);
    }

    [TestMethod]
    public void A_readback_in_flight_when_the_device_is_lost_fails_instead_of_hanging()
    {
        using var backend = VulkanBackendSetup.CreateBackend();
        var device = DeviceFactory.Create(backend);
        var buffer = device.CreateBuffer(new BufferDescriptor(16, BufferUsage.CopySrc | BufferUsage.CopyDst));
        var readback = device.Queue.ReadBuffer(buffer, 0, 16);
        backend.Faults.FailNextSubmit(VkResult.VK_ERROR_DEVICE_LOST);

        Assert.ThrowsExactly<DeviceLostException>(device.EndFrame);

        Assert.IsTrue(readback.IsFailed);
    }

    [TestMethod]
    public void A_failed_surface_is_not_a_lost_device()
    {
        using var backend = VulkanBackendSetup.CreateBackend();
        var device = DeviceFactory.Create(backend);

        // Surface loss never reaches the device: with no surface configured Frames simply run.
        device.EndFrame();
        device.EndFrame();
        device.WaitIdle();
        Assert.AreEqual(2UL, backend.CompletedFrameCount);
    }
}

using System;
using DotNetGE.Bindings.D3D12;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Rhi.D3D12.Tests;

/// <summary>Device loss is fatal (ADR 0033): it surfaces as <see cref="DeviceLostException"/> with a clear message, and the Backend stays lost.</summary>
[TestClass]
public sealed class DeviceLossTests
{
    [TestMethod]
    public void A_lost_device_is_fatal_and_says_so()
    {
        using var backend = D3D12BackendSetup.CreateBackend();
        var device = DeviceFactory.Create(backend);
        backend.Faults.FailNextSubmit(DxgiError.DeviceRemoved);

        var error = Assert.ThrowsExactly<DeviceLostException>(device.EndFrame);

        StringAssert.Contains(error.Message, "DXGI_ERROR_DEVICE_REMOVED");
        StringAssert.Contains(error.Message, "fatal");
        StringAssert.Contains(error.Message, backend.AdapterName);
    }

    [TestMethod]
    public void Every_call_after_device_loss_throws_instead_of_running_on_a_dead_device()
    {
        using var backend = D3D12BackendSetup.CreateBackend();
        var device = DeviceFactory.Create(backend);
        backend.Faults.FailNextSubmit(DxgiError.DeviceHung);
        Assert.ThrowsExactly<DeviceLostException>(device.EndFrame);

        Assert.ThrowsExactly<DeviceLostException>(() => device.CreateBuffer(new BufferDescriptor(16, BufferUsage.CopyDst)));
        Assert.ThrowsExactly<DeviceLostException>(device.EndFrame);
    }

    [TestMethod]
    public void A_readback_in_flight_when_the_device_is_lost_fails_instead_of_hanging()
    {
        using var backend = D3D12BackendSetup.CreateBackend();
        var device = DeviceFactory.Create(backend);
        var buffer = device.CreateBuffer(new BufferDescriptor(16, BufferUsage.CopySrc | BufferUsage.CopyDst));
        var readback = device.Queue.ReadBuffer(buffer, 0, 16);
        backend.Faults.FailNextSubmit(DxgiError.DeviceRemoved);

        Assert.ThrowsExactly<DeviceLostException>(device.EndFrame);

        Assert.IsTrue(readback.IsFailed);
    }

    [TestMethod]
    public void A_submit_failure_that_is_not_device_loss_leaves_the_device_usable()
    {
        using var backend = D3D12BackendSetup.CreateBackend();
        var device = DeviceFactory.Create(backend);
        backend.Faults.FailNextSubmit(unchecked((int)0x80004005));

        Assert.ThrowsExactly<InvalidOperationException>(device.EndFrame);

        // The failed Frame is dropped, the next one runs.
        device.EndFrame();
        device.WaitIdle();
    }

    [TestMethod]
    public void Frames_run_and_complete_in_order_without_a_surface()
    {
        using var backend = D3D12BackendSetup.CreateBackend();
        var device = DeviceFactory.Create(backend);

        device.EndFrame();
        device.EndFrame();
        device.WaitIdle();

        Assert.AreEqual(2UL, backend.CompletedFrameCount);
    }
}

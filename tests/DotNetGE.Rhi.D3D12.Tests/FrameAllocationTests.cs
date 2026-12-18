using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Rhi.D3D12.Tests;

/// <summary>
/// What a Frame costs the managed heap on the Direct3D 12 Backend (showcase-demos ticket 16). The Backend recorded every Command Encoder into a new list that doubled its way up to the Frame's command count, so a Frame of
/// thousands of draws allocated about 215 bytes per draw, in lists large enough to live on the large object heap and to cost gen1 and gen2 collections. The lists are reused now: a Frame allocates what it did the Frame
/// before, whatever its size.
/// </summary>
[TestClass]
public sealed class FrameAllocationTests
{
    private const ulong CopySize = 256;
    private const ulong BufferSize = 1 << 20;
    private const int WarmupFrames = 40;
    private const int MeasuredFrames = 200;

    private static void RecordAndSubmit(Device device, BufferHandle source, BufferHandle destination, int copies)
    {
        var encoder = device.CreateCommandEncoder("allocation");
        for (var i = 0; i < copies; i++)
        {
            var offset = (ulong)(i % 4096) * CopySize;
            encoder.CopyBufferToBuffer(source, offset, destination, offset, CopySize);
        }

        encoder.Finish();
        device.Queue.Submit(encoder);
        device.EndFrame();
    }

    /// <summary>The managed bytes one Frame of <paramref name="copies"/> commands allocates once the Backend is warm, and the collections the run caused.</summary>
    private static (long BytesPerFrame, int Gen1, int Gen2) Measure(Device device, BufferHandle source, BufferHandle destination, int copies)
    {
        for (var i = 0; i < WarmupFrames; i++)
        {
            RecordAndSubmit(device, source, destination, copies);
        }

        device.WaitIdle();
        var gen1 = GC.CollectionCount(1);
        var gen2 = GC.CollectionCount(2);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < MeasuredFrames; i++)
        {
            RecordAndSubmit(device, source, destination, copies);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        device.WaitIdle();
        return (allocated / MeasuredFrames, GC.CollectionCount(1) - gen1, GC.CollectionCount(2) - gen2);
    }

    [TestMethod]
    public void A_Frame_of_thousands_of_commands_allocates_no_more_than_a_Frame_of_a_few_and_causes_no_gen1_or_gen2_collection()
    {
        using var backend = D3D12BackendSetup.CreateBackend();
        var device = DeviceFactory.Create(backend);
        var source = device.CreateBuffer(new BufferDescriptor(BufferSize, BufferUsage.CopySrc | BufferUsage.CopyDst, "allocation source"));
        var destination = device.CreateBuffer(new BufferDescriptor(BufferSize, BufferUsage.CopySrc | BufferUsage.CopyDst, "allocation destination"));

        var small = Measure(device, source, destination, copies: 8);
        var large = Measure(device, source, destination, copies: 6000);

        Console.WriteLine($"8 commands: {small.BytesPerFrame} B per Frame; 6000 commands: {large.BytesPerFrame} B per Frame; gen1 {large.Gen1}, gen2 {large.Gen2}");
        Assert.IsTrue(
            large.BytesPerFrame <= small.BytesPerFrame + 4096,
            $"6000 commands allocated {large.BytesPerFrame} B per Frame against {small.BytesPerFrame} B for 8: the cost grows with the commands, so the command storage is not being reused");
        Assert.AreEqual(0, large.Gen1, "gen1 collections while recording 6000 commands per Frame");
        Assert.AreEqual(0, large.Gen2, "gen2 collections while recording 6000 commands per Frame");
        Assert.AreEqual(0, device.TakeDiagnostics().Count);
    }
}

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Rhi.Null.Tests;

/// <summary>
/// Validating a bind group costs the Frame no memory (showcase-demos/14): the check of a group's dynamic offsets used to build a list and sort it with a delegate on every call, and a Frame of a few hundred
/// skinned characters sets one group per character, so the cost grew with the number of draws. The same calls are made on a Device with the validation layer off, whose cost is the Backend's recording alone,
/// and the Device with it on must allocate the same: what the check adds is nothing.
/// </summary>
[TestClass]
public sealed class BindGroupAllocationTests
{
    private const int Calls = 400;

    [TestMethod]
    public void Validating_bind_groups_with_and_without_a_dynamic_offset_allocates_nothing_more_than_not_validating()
    {
        var unchecked_ = Measure(validation: false);
        var validated = Measure(validation: true);

        Assert.IsTrue(unchecked_ > 0, "the Backend's own recording of the calls allocates something, or the measure saw nothing");
        Assert.AreEqual(unchecked_, validated, $"{2 * Calls} SetBindGroup calls allocated {unchecked_} bytes unvalidated and {validated} validated");
    }

    private static long Measure(bool validation)
    {
        var device = DeviceFactory.Create(new NullBackend(), new DeviceOptions { Validation = validation });
        var target = device.CreateTexture(new TextureDescriptor(16, 16, TextureFormat.Rgba8Unorm, TextureUsage.RenderAttachment));
        var plainLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor([new BindGroupLayoutEntry(0, ShaderStage.Vertex, BindingKind.UniformBuffer)]));
        var dynamicLayout = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor([new BindGroupLayoutEntry(0, ShaderStage.Vertex, BindingKind.UniformBuffer, HasDynamicOffset: true)]));
        var uniforms = device.CreateBuffer(new BufferDescriptor(4096, BufferUsage.Uniform));
        var plain = device.CreateBindGroup(new BindGroupDescriptor(plainLayout, [BindGroupEntry.ForBuffer(0, uniforms, 0, 256)]));
        var dynamic = device.CreateBindGroup(new BindGroupDescriptor(dynamicLayout, [BindGroupEntry.ForBuffer(0, uniforms, 0, 256)]));

        var allocated = 0L;
        for (var frame = 0; frame < 3; frame++)
        {
            var encoder = device.CreateCommandEncoder();
            var pass = encoder.BeginRenderPass(new RenderPassDescriptor([new RenderPassColorAttachment(target, LoadOp.Clear, StoreOp.Store)]));
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < Calls; i++)
            {
                pass.SetBindGroup(0, plain);
                pass.SetBindGroup(1, dynamic, [(uint)(i % 8 * 256)]);
            }

            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            pass.End();
            encoder.Finish();
            device.Queue.Submit(encoder);
            device.EndFrame();
        }

        Assert.AreEqual(0, device.TakeDiagnostics().Count, "the groups are valid, so the validation reports nothing");
        return allocated;
    }
}

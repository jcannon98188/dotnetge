using System;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Conformance.Rhi;

/// <summary>
/// Instanced indexed draws (ADR 0037): <c>drawIndexed</c> with an instance count and a first instance, read back from a draw. The shader places a quad in the cell of a 4 by 4 grid that
/// <c>instance_index</c> names, so a texel is magenta exactly when a draw produced that instance index, with the first instance added to the instance's position in the draw as WebGPU defines
/// <c>instance_index</c>. Every Backend must agree, because the 3D Renderer reads an object's data by <c>instance_index</c> and gives each batch of identical instances one draw.
/// </summary>
public static class InstanceCases
{
    private static readonly byte[] s_cleared = [0, 0, 0, 255];

    /// <summary>Asserts that exactly the cells of <paramref name="drawn"/> (numbered by instance index) are magenta in the 16 by 16 target and every other cell is the clear color.</summary>
    private static void AssertCells(Device device, TextureHandle color, ReadOnlySpan<int> drawn, string what)
    {
        var pixels = Gpu.Await(device, device.Queue.ReadTexture(color, 0)).Span;
        Assert.Equal(16 * 16 * 4, pixels.Length, what + ": the size of the readback");
        for (var cell = 0; cell < 16; cell++)
        {
            var expected = drawn.Contains(cell) ? Gpu.Magenta : s_cleared;
            var column = cell & 3;
            var row = cell >> 2;
            for (var y = 4 * (3 - row); y < (4 * (3 - row)) + 4; y++)
            {
                for (var x = 4 * column; x < (4 * column) + 4; x++)
                {
                    var texel = pixels.Slice(((y * 16) + x) * 4, 4);
                    if (!texel.SequenceEqual(expected))
                    {
                        Assert.Fail($"{what}: cell {cell} (instance index {cell}) at texel ({x}, {y}) is [{Gpu.Hex(texel)}] but should be [{Gpu.Hex(expected)}] ({(drawn.Contains(cell) ? "drawn" : "not drawn")})");
                    }
                }
            }
        }
    }

    [Case(RhiCapabilities.Results)]
    public static void An_instanced_draw_runs_each_instance_with_its_own_instance_index_counted_from_the_first_instance()
    {
        var device = RhiConformance.NewDevice();

        // Three instances starting at 5: the instance indices are 5, 6 and 7, so exactly those cells are drawn.
        AssertCells(device, Gpu.DrawInstances(device, (3, 5)), [5, 6, 7], "three instances from instance 5");

        // The same draw from instance 0 puts them in cells 0 to 2, so the first instance, and not the draw's position, is what the index counts from.
        AssertCells(device, Gpu.DrawInstances(device, (3, 0)), [0, 1, 2], "three instances from instance 0");

        // A single instance far into the range: the first instance reaches the shader unchanged for a draw of one, as the 3D Renderer's unbatched draws rely on.
        AssertCells(device, Gpu.DrawInstances(device, (1, 15)), [15], "one instance at instance 15");
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void Instanced_draws_in_one_pass_do_not_leak_their_first_instance_into_the_next_draw()
    {
        var device = RhiConformance.NewDevice();

        // Two draws in one pass, the second with a lower first instance than the first one ended on: the Backends that pass the first instance in a root constant must set it for each draw.
        AssertCells(device, Gpu.DrawInstances(device, (2, 12), (2, 1)), [12, 13, 1, 2], "draws of two instances from 12 and from 1");
        AssertCells(device, Gpu.DrawInstances(device, (1, 9), (1, 0), (1, 9)), [9, 0], "single draws from 9, 0 and 9");
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_draw_of_no_instances_draws_nothing_and_a_draw_of_all_sixteen_draws_every_cell()
    {
        var device = RhiConformance.NewDevice();

        AssertCells(device, Gpu.DrawInstances(device, (0, 0)), [], "no instances");
        AssertCells(device, Gpu.DrawInstances(device, (0, 4), (2, 4)), [4, 5], "no instances, then two");
        AssertCells(device, Gpu.DrawInstances(device, (16, 0)), [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15], "sixteen instances");
        RhiConformance.Clean(device);
    }
}

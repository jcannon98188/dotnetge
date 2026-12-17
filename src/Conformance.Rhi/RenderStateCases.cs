using System;
using System.Runtime.InteropServices;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Conformance.Rhi;

/// <summary>
/// Render state Cases: the cull mode, front-face winding, depth write and depth bias of a render pipeline, each read back from a draw and compared with values worked out by hand (ADR 0008,
/// ADR 0033, ADR 0035). The culling Cases read the color attachment; the depth Cases read a Depth32Float attachment, so the bias is seen as the number it adds and not as a picture.
/// </summary>
public static class RenderStateCases
{
    // One triangle that covers the whole 16x16 viewport at depth z. Clip space has +Y up (as in WebGPU), so (-1,-1), (3,-1), (-1,3) turn counterclockwise: the cross product of its first two edges is positive.
    private static float[] CounterclockwiseTriangle(float z = 0f) => [-1, -1, z, 1, 3, -1, z, 1, -1, 3, z, 1];

    private static float[] ClockwiseTriangle(float z = 0f) => [-1, -1, z, 1, -1, 3, z, 1, 3, -1, z, 1];

    private static readonly byte[] s_cleared = [0, 0, 0, 255];

    [Case(RhiCapabilities.Results)]
    public static void Cull_mode_and_front_face_decide_which_windings_are_drawn()
    {
        var device = RhiConformance.NewDevice();

        // (cull, front face, triangle is counterclockwise, drawn). A counterclockwise triangle is a front face when the front face is counterclockwise and a back face when it is clockwise.
        (CullMode Cull, FrontFace Front, bool Counterclockwise, bool Drawn)[] rows =
        [
            (CullMode.None, FrontFace.CounterClockwise, true, true),
            (CullMode.None, FrontFace.CounterClockwise, false, true),
            (CullMode.None, FrontFace.Clockwise, true, true),
            (CullMode.None, FrontFace.Clockwise, false, true),
            (CullMode.Back, FrontFace.CounterClockwise, true, true),
            (CullMode.Back, FrontFace.CounterClockwise, false, false),
            (CullMode.Back, FrontFace.Clockwise, true, false),
            (CullMode.Back, FrontFace.Clockwise, false, true),
            (CullMode.Front, FrontFace.CounterClockwise, true, false),
            (CullMode.Front, FrontFace.CounterClockwise, false, true),
            (CullMode.Front, FrontFace.Clockwise, true, true),
            (CullMode.Front, FrontFace.Clockwise, false, false),
        ];

        foreach (var (cull, front, counterclockwise, drawn) in rows)
        {
            var pipeline = Gpu.StatePipeline(device, cull, front);
            var (color, _) = Gpu.DrawTriangle(device, pipeline, counterclockwise ? CounterclockwiseTriangle() : ClockwiseTriangle());
            var what = $"cull {cull}, front face {front}, a {(counterclockwise ? "counterclockwise" : "clockwise")} triangle";
            Gpu.EveryTexel(Gpu.Await(device, device.Queue.ReadTexture(color, 0)).Span, drawn ? Gpu.Magenta : s_cleared, what + (drawn ? " is drawn" : " is culled"));
        }

        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_pipeline_that_does_not_write_depth_leaves_the_depth_attachment_as_it_was()
    {
        var device = RhiConformance.NewDevice();

        // Depth 0.25 passes the "less" test against a cleared 1.0. 0.25f is 0x3E800000 and 1.0f is 0x3F800000 (little endian).
        var writing = Gpu.DrawTriangle(device, Gpu.StatePipeline(device, depthWrite: true), CounterclockwiseTriangle(0.25f));
        var silent = Gpu.DrawTriangle(device, Gpu.StatePipeline(device, depthWrite: false), CounterclockwiseTriangle(0.25f));

        Gpu.EveryTexel(Gpu.Await(device, device.Queue.ReadTexture(writing.Depth, 0)).Span, [0x00, 0x00, 0x80, 0x3E], "the depth after a draw with depth write on");
        Gpu.EveryTexel(Gpu.Await(device, device.Queue.ReadTexture(silent.Depth, 0)).Span, [0x00, 0x00, 0x80, 0x3F], "the depth after a draw with depth write off");
        Gpu.EveryTexel(Gpu.Await(device, device.Queue.ReadTexture(silent.Color, 0)).Span, Gpu.Magenta, "the color after a draw with depth write off (the depth test still passes, so it is drawn)");
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_constant_depth_bias_moves_the_written_depth_by_that_many_units()
    {
        var device = RhiConformance.NewDevice();

        // For Depth32Float the unit is 2^(exponent of the triangle's largest depth - 23). The triangle is flat at 0.5, whose exponent is -1, so one unit is 2^-24 and 2^22 units are 0.25.
        // 0.5f is 0x3F000000, 0.75f is 0x3F400000 and 0.25f is 0x3E800000.
        var none = Gpu.DrawTriangle(device, Gpu.StatePipeline(device), CounterclockwiseTriangle(0.5f));
        var farther = Gpu.DrawTriangle(device, Gpu.StatePipeline(device, bias: new DepthBias(Constant: 1 << 22)), CounterclockwiseTriangle(0.5f));
        var nearer = Gpu.DrawTriangle(device, Gpu.StatePipeline(device, bias: new DepthBias(Constant: -(1 << 22))), CounterclockwiseTriangle(0.5f));

        Gpu.EveryTexel(Gpu.Await(device, device.Queue.ReadTexture(none.Depth, 0)).Span, [0x00, 0x00, 0x00, 0x3F], "the depth with no bias");
        EveryDepth(device, farther.Depth, 0.75f, "the depth with a bias of +2^22 units");
        EveryDepth(device, nearer.Depth, 0.25f, "the depth with a bias of -2^22 units");
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_slope_scaled_depth_bias_follows_the_triangles_depth_slope()
    {
        var device = RhiConformance.NewDevice();

        // The depth is 0.25 at the left edge of the viewport and 0.5 at the right one: 0.25 / 16 pixels is 2^-6 per pixel along x, 0 along y. A slope scale of 4 adds 4 * 2^-6 = 0.0625 everywhere,
        // and a flat triangle has no slope, so the same scale adds nothing to it. Depth at the center of pixel column c is 0.25 + (c + 0.5) / 64.
        float[] ramp = [-1, -1, 0.25f, 1, 3, -1, 0.75f, 1, -1, 3, 0.25f, 1];
        var plain = Gpu.DrawTriangle(device, Gpu.StatePipeline(device), ramp);
        var scaled = Gpu.DrawTriangle(device, Gpu.StatePipeline(device, bias: new DepthBias(SlopeScale: 4f)), ramp);
        var flat = Gpu.DrawTriangle(device, Gpu.StatePipeline(device, bias: new DepthBias(SlopeScale: 4f)), CounterclockwiseTriangle(0.5f));

        var plainDepth = ReadDepth(device, plain.Depth);
        var scaledDepth = ReadDepth(device, scaled.Depth);
        for (var column = 0; column < 16; column++)
        {
            var expected = 0.25f + (column + 0.5f) / 64f;
            for (var row = 0; row < 16; row++)
            {
                AssertDepth(plainDepth[row * 16 + column], expected, $"the depth with no bias at ({column}, {row})");
                AssertDepth(scaledDepth[row * 16 + column], expected + 0.0625f, $"the depth with a slope scale of 4 at ({column}, {row})");
            }
        }

        EveryDepth(device, flat.Depth, 0.5f, "the depth of a flat triangle with a slope scale of 4");
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_depth_bias_clamp_limits_the_bias_from_above_and_from_below()
    {
        var device = RhiConformance.NewDevice();

        // 2^22 units are 0.25 at depth 0.5. A clamp of 0.0625 caps a positive bias at 0.0625 (0.5625 is 0x3F100000), and the same clamp as a negative number floors a negative bias at -0.0625 (0.4375 is 0x3EE00000).
        var above = Gpu.DrawTriangle(device, Gpu.StatePipeline(device, bias: new DepthBias(Constant: 1 << 22, Clamp: 0.0625f)), CounterclockwiseTriangle(0.5f));
        var below = Gpu.DrawTriangle(device, Gpu.StatePipeline(device, bias: new DepthBias(Constant: -(1 << 22), Clamp: -0.0625f)), CounterclockwiseTriangle(0.5f));
        var loose = Gpu.DrawTriangle(device, Gpu.StatePipeline(device, bias: new DepthBias(Constant: 1 << 22, Clamp: 0.5f)), CounterclockwiseTriangle(0.5f));

        EveryDepth(device, above.Depth, 0.5625f, "the depth with a bias of +0.25 clamped to 0.0625");
        EveryDepth(device, below.Depth, 0.4375f, "the depth with a bias of -0.25 clamped to -0.0625");
        EveryDepth(device, loose.Depth, 0.75f, "the depth with a bias of +0.25 under a clamp of 0.5");
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.ApiSemantics)]
    public static void Invalid_render_state_is_reported_and_the_defaults_are_valid()
    {
        var device = RhiConformance.NewDevice();
        var shader = Gpu.StateShader(device);
        var layout = Gpu.PipelineLayout(device);

        RenderPipelineDescriptor Pipeline() => new(layout, new ProgrammableStage(shader, "vs"))
        {
            Fragment = new ProgrammableStage(shader, "fs"),
            ColorFormats = [TextureFormat.Rgba8Unorm],
            VertexBuffers = [new VertexBufferLayout(16, [new VertexAttribute(VertexFormat.Float32x4, 0, 0)])],
        };

        var defaults = Pipeline();
        Assert.Equal(CullMode.None, defaults.CullMode, "a pipeline does not cull by default");
        Assert.Equal(FrontFace.CounterClockwise, defaults.FrontFace, "the front face is counterclockwise by default");
        Assert.True(defaults.DepthBias.IsZero, "a pipeline has no depth bias by default");
        Assert.True(defaults.DepthWriteEnabled, "a pipeline writes depth by default");

        Assert.False(device.CreateRenderPipeline(defaults with { CullMode = CullMode.Back, FrontFace = FrontFace.Clockwise, DepthBias = new DepthBias(-3, 1.5f, 2f), DepthFormat = TextureFormat.Depth32Float }).IsNull);
        RhiConformance.Clean(device);

        Assert.True(device.CreateRenderPipeline(defaults with { CullMode = (CullMode)7 }).IsNull);
        Assert.True(device.CreateRenderPipeline(defaults with { FrontFace = (FrontFace)7 }).IsNull);
        Assert.True(device.CreateRenderPipeline(defaults with { DepthBias = new DepthBias(0, float.NaN, 0f) }).IsNull);
        Assert.True(device.CreateRenderPipeline(defaults with { DepthBias = new DepthBias(0, 0f, float.PositiveInfinity) }).IsNull);
        Assert.True(device.CreateRenderPipeline(defaults with { Topology = PrimitiveTopology.LineList, DepthBias = new DepthBias(1, 0f, 0f) }).IsNull);

        RhiConformance.Reported(
            device,
            ValidationError.InvalidRenderPipeline,
            ValidationError.InvalidRenderPipeline,
            ValidationError.InvalidRenderPipeline,
            ValidationError.InvalidRenderPipeline,
            ValidationError.InvalidRenderPipeline);
    }

    private static float[] ReadDepth(Device device, TextureHandle depth)
    {
        var values = MemoryMarshal.Cast<byte, float>(Gpu.Await(device, device.Queue.ReadTexture(depth, 0)).Span).ToArray();
        Assert.Equal(16 * 16, values.Length, "the depth readback holds 16x16 texels");
        return values;
    }

    /// <summary>Asserts a depth value is <paramref name="expected"/>, within what two Backends' depth bias arithmetic may differ by.</summary>
    private static void AssertDepth(float actual, float expected, string what) =>
        Assert.True(Math.Abs(actual - expected) <= 0.001f, $"{what} is {actual} but should be {expected}");

    /// <summary>Asserts every texel of the Depth32Float attachment is <paramref name="expected"/>.</summary>
    private static void EveryDepth(Device device, TextureHandle depth, float expected, string what)
    {
        var values = ReadDepth(device, depth);
        for (var i = 0; i < values.Length; i++)
        {
            AssertDepth(values[i], expected, $"{what}: texel {i}");
        }
    }
}

using System;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Conformance.Rhi;

/// <summary>
/// Result Cases for the Baseline texture formats (ADR 0008): every format a Game can rely on is cleared and written, and its bytes read back. The expected texels are literals
/// worked out from the format definitions (for example 1.0 as an IEEE half is 0x3C00, so the little-endian bytes are 00 3C), not computed by the Backend's own conversion.
/// </summary>
public static class FormatCases
{
    // A clear of (R=1, G=0, B=0, A=1) in each color format, little-endian, one texel.
    private static readonly (TextureFormat Format, byte[] Texel)[] s_redClears =
    [
        (TextureFormat.R8Unorm, [0xFF]),
        (TextureFormat.Rg8Unorm, [0xFF, 0x00]),
        (TextureFormat.Rgba8Unorm, [0xFF, 0x00, 0x00, 0xFF]),
        (TextureFormat.Rgba8UnormSrgb, [0xFF, 0x00, 0x00, 0xFF]),
        (TextureFormat.Bgra8Unorm, [0x00, 0x00, 0xFF, 0xFF]),
        (TextureFormat.Bgra8UnormSrgb, [0x00, 0x00, 0xFF, 0xFF]),
        (TextureFormat.R16Float, [0x00, 0x3C]),
        (TextureFormat.Rgba16Float, [0x00, 0x3C, 0x00, 0x00, 0x00, 0x00, 0x00, 0x3C]),
        (TextureFormat.R32Float, [0x00, 0x00, 0x80, 0x3F]),
        (TextureFormat.Rgba32Float, [0x00, 0x00, 0x80, 0x3F, 0, 0, 0, 0, 0, 0, 0, 0, 0x00, 0x00, 0x80, 0x3F]),
    ];

    private static readonly TextureFormat[] s_writable =
    [
        TextureFormat.R8Unorm, TextureFormat.Rg8Unorm, TextureFormat.Rgba8Unorm, TextureFormat.Rgba8UnormSrgb, TextureFormat.Bgra8Unorm, TextureFormat.Bgra8UnormSrgb,
        TextureFormat.R16Float, TextureFormat.Rgba16Float, TextureFormat.R32Float, TextureFormat.Rgba32Float,
    ];

    [Case(RhiCapabilities.Results)]
    public static void Every_baseline_color_format_clears_to_its_exact_texel_bytes()
    {
        foreach (var (format, texel) in s_redClears)
        {
            var device = RhiConformance.NewDevice();
            var target = Gpu.Texture(device, TextureUsage.RenderAttachment | TextureUsage.CopySrc, format, 4);
            var encoder = device.CreateCommandEncoder();
            encoder.BeginRenderPass(new RenderPassDescriptor([new RenderPassColorAttachment(target, LoadOp.Clear, StoreOp.Store, new Color(1, 0, 0, 1))])).End();
            encoder.Finish();
            device.Queue.Submit(encoder);

            var bytes = Gpu.Await(device, device.Queue.ReadTexture(target, 0));

            Assert.Equal(4 * 4 * texel.Length, bytes.Length, format + ": the readback is 4x4 tightly packed texels");
            Gpu.EveryTexel(bytes.Span, texel, format.ToString());
            RhiConformance.Clean(device);
        }
    }

    [Case(RhiCapabilities.Results)]
    public static void Every_baseline_color_format_round_trips_a_texture_write()
    {
        foreach (var format in s_writable)
        {
            var device = RhiConformance.NewDevice();
            var texture = Gpu.Texture(device, TextureUsage.CopyDst | TextureUsage.CopySrc | TextureUsage.TextureBinding, format, 4);
            var rowBytes = (int)(4 * TextureFormats.BytesPerTexel(format));
            // The pattern is 1, 2, 3 ... so a swapped, shifted or dropped byte shows as the first wrong index.
            var data = new byte[rowBytes * 4];
            for (var i = 0; i < data.Length; i++)
            {
                data[i] = (byte)(i + 1);
            }

            device.Queue.WriteTexture(texture, new TextureWriteRegion(0, 0, 0, 4, 4, (uint)rowBytes), data);

            Gpu.SameBytes(data, Gpu.Await(device, device.Queue.ReadTexture(texture, 0)).Span, format + " after a write");
            RhiConformance.Clean(device);
        }
    }

    [Case(RhiCapabilities.Results)]
    public static void Depth32Float_clears_to_the_requested_depth()
    {
        var device = RhiConformance.NewDevice();
        var depth = Gpu.Texture(device, TextureUsage.RenderAttachment | TextureUsage.CopySrc, TextureFormat.Depth32Float, 4);
        var encoder = device.CreateCommandEncoder();
        encoder.BeginRenderPass(new RenderPassDescriptor([], new RenderPassDepthAttachment(depth, LoadOp.Clear, StoreOp.Store, 0.5f))).End();
        encoder.Finish();
        device.Queue.Submit(encoder);

        // 0.5f is 0x3F000000, so the little-endian bytes are 00 00 00 3F.
        Gpu.EveryTexel(Gpu.Await(device, device.Queue.ReadTexture(depth, 0)).Span, [0x00, 0x00, 0x00, 0x3F], "Depth32Float cleared to 0.5");
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void Depth24Plus_is_usable_as_a_depth_attachment()
    {
        // Depth24Plus is "at least 24 bits", so its stored bits are the Backend's choice and a value check would test the choice, not the contract.
        // What is promised is that it works as an attachment: it clears and the work completes cleanly.
        var device = RhiConformance.NewDevice();
        var depth = Gpu.Texture(device, TextureUsage.RenderAttachment, TextureFormat.Depth24Plus, 8);
        var encoder = device.CreateCommandEncoder();
        encoder.BeginRenderPass(new RenderPassDescriptor([], new RenderPassDepthAttachment(depth, LoadOp.Clear, StoreOp.Discard, 1f))).End();
        encoder.Finish();
        device.Queue.Submit(encoder);

        Gpu.EndFrames(device, 3);
        device.WaitIdle();
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_color_and_a_depth_attachment_can_share_a_pass()
    {
        var device = RhiConformance.NewDevice();
        var color = Gpu.Texture(device, TextureUsage.RenderAttachment | TextureUsage.CopySrc, TextureFormat.Rgba8Unorm, 4);
        var depth = Gpu.Texture(device, TextureUsage.RenderAttachment | TextureUsage.CopySrc, TextureFormat.Depth32Float, 4);
        var encoder = device.CreateCommandEncoder();
        encoder.BeginRenderPass(new RenderPassDescriptor(
            [new RenderPassColorAttachment(color, LoadOp.Clear, StoreOp.Store, new Color(0, 1, 0, 1))],
            new RenderPassDepthAttachment(depth, LoadOp.Clear, StoreOp.Store, 1f))).End();
        encoder.Finish();
        device.Queue.Submit(encoder);

        Gpu.EveryTexel(Gpu.Await(device, device.Queue.ReadTexture(color, 0)).Span, [0, 255, 0, 255], "the color attachment");
        // 1.0f is 0x3F800000.
        Gpu.EveryTexel(Gpu.Await(device, device.Queue.ReadTexture(depth, 0)).Span, [0x00, 0x00, 0x80, 0x3F], "the depth attachment");
        RhiConformance.Clean(device);
    }

    [Case(RhiCapabilities.Results)]
    public static void A_texture_array_reads_back_every_layer_layer_major()
    {
        var device = RhiConformance.NewDevice();
        // Two 2x2 layers. A Queue write fills layer 0 only (TextureWriteRegion has no layer), so the layout contract is checked on layer 0
        // and on the size of the whole readback.
        var texture = device.CreateTexture(new TextureDescriptor(2, 2, TextureFormat.Rgba8Unorm, TextureUsage.CopyDst | TextureUsage.CopySrc, DepthOrArrayLayers: 2));
        byte[] layer0 = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];

        device.Queue.WriteTexture(texture, new TextureWriteRegion(0, 0, 0, 2, 2, 8), layer0);
        var bytes = Gpu.Await(device, device.Queue.ReadTexture(texture, 0));

        Assert.Equal(2 * 2 * 4 * 2, bytes.Length, "the readback holds both layers");
        Gpu.SameBytes(layer0, bytes.Span[..16], "layer 0 comes first");
        RhiConformance.Clean(device);
    }
}

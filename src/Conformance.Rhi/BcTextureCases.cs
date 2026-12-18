using System;
using System.Linq;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Conformance.Rhi;

/// <summary>
/// Cases for the BC (block-compressed) texture formats and the <c>texture-compression-bc</c> Feature (ADR 0037). A BC texel is not addressable: the unit is a 4x4 block of 8 bytes (BC1, BC4) or 16 bytes
/// (BC3, BC5, BC7), so a write's rows and a readback's rows are rows of blocks. The block sizes below are literals from the format definitions, not read from the RHI's own tables.
/// </summary>
public static class BcTextureCases
{
    private const string BcFeature = RhiCapabilities.FeaturePrefix + "texture-compression-bc";

    private static readonly (TextureFormat Format, int BlockBytes)[] s_formats =
    [
        (TextureFormat.Bc1RgbaUnorm, 8),
        (TextureFormat.Bc1RgbaUnormSrgb, 8),
        (TextureFormat.Bc3RgbaUnorm, 16),
        (TextureFormat.Bc3RgbaUnormSrgb, 16),
        (TextureFormat.Bc4RUnorm, 8),
        (TextureFormat.Bc5RgUnorm, 16),
        (TextureFormat.Bc7RgbaUnorm, 16),
        (TextureFormat.Bc7RgbaUnormSrgb, 16),
    ];

    private const TextureUsage Upload = TextureUsage.CopyDst | TextureUsage.CopySrc | TextureUsage.TextureBinding;

    [Case(RhiCapabilities.ApiSemantics)]
    public static void A_BC_texture_is_accepted_exactly_when_the_Feature_is_advertised()
    {
        var device = RhiConformance.NewDevice();
        var advertised = device.Features.Contains("texture-compression-bc");
        foreach (var (format, _) in s_formats)
        {
            device.CreateTexture(new TextureDescriptor(8, 8, format, Upload));
            if (advertised)
            {
                RhiConformance.Clean(device);
            }
            else
            {
                RhiConformance.Reported(device, ValidationError.InvalidTextureDescriptor);
            }
        }
    }

    [Case(RhiCapabilities.ApiSemantics, BcFeature)]
    public static void A_BC_texture_is_a_whole_number_of_blocks_and_is_only_sampled_and_copied()
    {
        var device = RhiConformance.NewDevice();

        device.CreateTexture(new TextureDescriptor(8, 12, TextureFormat.Bc1RgbaUnorm, Upload));
        RhiConformance.Clean(device);

        device.CreateTexture(new TextureDescriptor(6, 8, TextureFormat.Bc1RgbaUnorm, Upload));
        device.CreateTexture(new TextureDescriptor(8, 10, TextureFormat.Bc7RgbaUnorm, Upload));
        device.CreateTexture(new TextureDescriptor(8, 8, TextureFormat.Bc3RgbaUnorm, TextureUsage.RenderAttachment));
        device.CreateTexture(new TextureDescriptor(8, 8, TextureFormat.Bc5RgUnorm, TextureUsage.StorageBinding));
        RhiConformance.Reported(
            device,
            ValidationError.InvalidTextureDescriptor,
            ValidationError.InvalidTextureDescriptor,
            ValidationError.InvalidTextureDescriptor,
            ValidationError.InvalidTextureDescriptor);
    }

    [Case(RhiCapabilities.ApiSemantics, BcFeature)]
    public static void A_BC_write_is_in_whole_blocks_unless_it_reaches_the_mip_edge_and_its_rows_are_rows_of_blocks()
    {
        var device = RhiConformance.NewDevice();
        var texture = device.CreateTexture(new TextureDescriptor(8, 8, TextureFormat.Bc1RgbaUnorm, Upload, MipLevelCount: 3));
        var blocks = new byte[4 * 8];

        // Mip 0 is 2x2 blocks (rows of 16 bytes); mip 1 is one block; mip 2 is 2x2 texels, which is a whole block's worth of the format and may be written whole.
        device.Queue.WriteTexture(texture, new TextureWriteRegion(0, 0, 0, 8, 8, 16), blocks);
        device.Queue.WriteTexture(texture, new TextureWriteRegion(1, 0, 0, 4, 4, 8), new byte[8]);
        device.Queue.WriteTexture(texture, new TextureWriteRegion(2, 0, 0, 2, 2, 8), new byte[8]);
        device.Queue.WriteTexture(texture, new TextureWriteRegion(0, 4, 4, 4, 4, 8), new byte[8]);
        RhiConformance.Clean(device);

        device.Queue.WriteTexture(texture, new TextureWriteRegion(0, 2, 0, 4, 4, 8), new byte[8]);
        device.Queue.WriteTexture(texture, new TextureWriteRegion(0, 0, 0, 6, 8, 16), blocks);
        device.Queue.WriteTexture(texture, new TextureWriteRegion(0, 0, 0, 8, 8, 8), blocks);
        device.Queue.WriteTexture(texture, new TextureWriteRegion(0, 0, 0, 8, 8, 16), new byte[20]);
        RhiConformance.Reported(
            device,
            ValidationError.TextureRegionInvalid,
            ValidationError.TextureRegionInvalid,
            ValidationError.TextureRegionInvalid,
            ValidationError.TextureRegionInvalid);
    }

    [Case(RhiCapabilities.Results, BcFeature)]
    public static void Every_BC_format_round_trips_its_blocks_through_a_write_and_a_readback_at_every_mip()
    {
        foreach (var (format, blockBytes) in s_formats)
        {
            var device = RhiConformance.NewDevice();
            var texture = device.CreateTexture(new TextureDescriptor(8, 8, format, Upload, MipLevelCount: 3));

            // Mip 0: 2x2 blocks, written with rows 16 bytes longer than a row of blocks needs, so the write's pitch is not the readback's.
            var mip0 = Pattern(4 * blockBytes, seed: 1);
            var stride = (2 * blockBytes) + 16;
            var padded = new byte[stride + (2 * blockBytes)];
            Array.Copy(mip0, 0, padded, 0, 2 * blockBytes);
            Array.Copy(mip0, 2 * blockBytes, padded, stride, 2 * blockBytes);
            device.Queue.WriteTexture(texture, new TextureWriteRegion(0, 0, 0, 8, 8, (uint)stride), padded);
            var mip1 = Pattern(blockBytes, seed: 101);
            device.Queue.WriteTexture(texture, new TextureWriteRegion(1, 0, 0, 4, 4, (uint)blockBytes), mip1);
            var mip2 = Pattern(blockBytes, seed: 201);
            device.Queue.WriteTexture(texture, new TextureWriteRegion(2, 0, 0, 2, 2, (uint)blockBytes), mip2);

            Gpu.SameBytes(mip0, Gpu.Await(device, device.Queue.ReadTexture(texture, 0)).Span, format + " mip 0 (2x2 blocks, tightly packed)");
            Gpu.SameBytes(mip1, Gpu.Await(device, device.Queue.ReadTexture(texture, 1)).Span, format + " mip 1 (one block)");
            Gpu.SameBytes(mip2, Gpu.Await(device, device.Queue.ReadTexture(texture, 2)).Span, format + " mip 2 (a 2x2 texel level is still one block)");
            RhiConformance.Clean(device);
        }
    }

    [Case(RhiCapabilities.Results, BcFeature)]
    public static void A_BC_write_of_one_block_changes_only_that_block()
    {
        var device = RhiConformance.NewDevice();
        var texture = device.CreateTexture(new TextureDescriptor(8, 8, TextureFormat.Bc7RgbaUnorm, Upload));
        var all = Pattern(4 * 16, seed: 3);
        device.Queue.WriteTexture(texture, new TextureWriteRegion(0, 0, 0, 8, 8, 32), all);

        var replacement = Pattern(16, seed: 77);
        device.Queue.WriteTexture(texture, new TextureWriteRegion(0, 4, 4, 4, 4, 16), replacement);

        // The block at (4, 4) is the last of the 2x2: bytes 48..63 of the tightly packed readback.
        var expected = all.ToArray();
        replacement.CopyTo(expected, 48);
        Gpu.SameBytes(expected, Gpu.Await(device, device.Queue.ReadTexture(texture, 0)).Span, "Bc7RgbaUnorm after rewriting the last block");
        RhiConformance.Clean(device);
    }

    /// <summary>Bytes seed, seed + 1, ... so a swapped, shifted or dropped byte is named by its first wrong index.</summary>
    private static byte[] Pattern(int length, int seed) => Enumerable.Range(0, length).Select(i => (byte)(seed + i)).ToArray();
}

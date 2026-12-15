using System;
using DotNetGE.Content.Build;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Content.Cases;

/// <summary>The managed BC texture encoder (ADR 0023, ADR 0033): determinism, quality against a named tolerance, and the one-format-per-profile rule.</summary>
public static class BcTextureCases
{
    [Case]
    public static void A_Target_Profile_selecting_ASTC_or_ETC2_fails_the_bake_with_a_named_diagnostic()
    {
        foreach (var format in new[] { TextureCompression.Astc, TextureCompression.Etc2 })
        {
            var request = Fixture.Request("android-arm64");
            request.TextureCompression = format;

            var error = Assert.Throws<BakeException>(() => ContentBaker.Bake(request));

            Assert.Equal(1, error.Diagnostics.Count);
            Assert.Equal("DNGEBK011", error.Diagnostics[0].Id);
            var message = error.Diagnostics[0].Message;
            Assert.True(message.Contains(format.Name, StringComparison.Ordinal) && message.Contains("android-arm64", StringComparison.Ordinal), message);
        }
    }

    [Case]
    public static void A_texture_compression_that_names_no_known_format_fails_the_bake_and_the_known_ones_are_an_open_set()
    {
        var request = Fixture.Request();
        request.TextureCompression = new TextureCompression("PVRTC");

        var error = Assert.Throws<BakeException>(() => ContentBaker.Bake(request));

        Assert.Equal("DNGEBK012", error.Diagnostics[0].Id);
        Assert.True(error.Diagnostics[0].Message.Contains("PVRTC", StringComparison.Ordinal), error.Diagnostics[0].Message);
        Assert.True(new TextureCompression("PVRTC").Equals(new TextureCompression("PVRTC")));
        Assert.True(TextureCompression.Parse("astc").Equals(TextureCompression.Astc), "the known names parse without regard to case");
        Assert.Equal("BC", default(TextureCompression).Name);
    }

    [Case]
    public static void BC_and_None_are_the_formats_with_an_encoder_and_both_bake()
    {
        Assert.True(TextureCompression.BC.HasEncoder);
        Assert.True(TextureCompression.None.HasEncoder);
        Assert.False(TextureCompression.Astc.HasEncoder);
        Assert.False(TextureCompression.Etc2.HasEncoder);

        foreach (var format in new[] { TextureCompression.BC, TextureCompression.None })
        {
            var request = Fixture.Request();
            request.TextureCompression = format;
            Assert.NotNull(ContentBaker.Bake(request));
        }
    }

    [Case]
    public static void BC4_output_is_byte_identical_across_encodes_and_decodes_within_the_named_tolerance()
    {
        var source = BcImages.Mask(37, 21);

        var first = BcEncoder.EncodeBc4(source, 37, 21);
        var second = BcEncoder.EncodeBc4(source, 37, 21);

        Assert.True(first.AsSpan().SequenceEqual(second), "two encodes of the same pixels differ");
        Assert.Equal(BcEncoder.ByteLength(BcFormat.Bc4, 37, 21), first.Length);
        var decoded = BcDecoder.DecodeBc4(first, 37, 21);
        var psnr = BcImages.Psnr(source, 4, decoded, 1, 37 * 21, 0);
        Assert.True(psnr >= BcImages.Bc4MinPsnrDb, $"BC4 decoded at {psnr:F2} dB, below the {BcImages.Bc4MinPsnrDb} dB tolerance");
    }

    [Case]
    public static void BC5_output_is_byte_identical_across_encodes_and_decodes_within_the_named_tolerance()
    {
        var source = BcImages.Normals(64, 48);

        var first = BcEncoder.EncodeBc5(source, 64, 48);
        var second = BcEncoder.EncodeBc5(source, 64, 48);

        Assert.True(first.AsSpan().SequenceEqual(second), "two encodes of the same pixels differ");
        Assert.Equal(BcEncoder.ByteLength(BcFormat.Bc5, 64, 48), first.Length);
        var decoded = BcDecoder.DecodeBc5(first, 64, 48);
        var psnr = BcImages.Psnr(source, 4, decoded, 2, 64 * 48, 0, 1);
        Assert.True(psnr >= BcImages.Bc5MinPsnrDb, $"BC5 decoded at {psnr:F2} dB, below the {BcImages.Bc5MinPsnrDb} dB tolerance");
    }

    [Case]
    public static void BC7_output_is_byte_identical_across_encodes_and_decodes_within_the_named_tolerance()
    {
        var source = BcImages.Color(125, 93);

        var first = BcEncoder.EncodeBc7(source, 125, 93);
        var second = BcEncoder.EncodeBc7(source, 125, 93);

        Assert.True(first.AsSpan().SequenceEqual(second), "two encodes of the same pixels differ");
        Assert.Equal(BcEncoder.ByteLength(BcFormat.Bc7, 125, 93), first.Length);
        var decoded = BcDecoder.DecodeBc7(first, 125, 93);
        var psnr = BcImages.Psnr(source, 4, decoded, 4, 125 * 93, 0, 1, 2, 3);
        Assert.True(psnr >= BcImages.Bc7MinPsnrDb, $"BC7 decoded at {psnr:F2} dB, below the {BcImages.Bc7MinPsnrDb} dB tolerance");
    }

    [Case]
    public static void A_flat_BC7_block_decodes_to_its_colour_within_one_level_and_an_opaque_one_keeps_full_alpha()
    {
        var flat = new byte[16 * 4];
        for (var i = 0; i < 16; i++)
        {
            flat[(i * 4) + 0] = 10;
            flat[(i * 4) + 1] = 200;
            flat[(i * 4) + 2] = 77;
            flat[(i * 4) + 3] = 255;
        }

        var decoded = BcDecoder.DecodeBc7(BcEncoder.EncodeBc7(flat, 4, 4), 4, 4);

        for (var i = 0; i < flat.Length; i++)
        {
            Assert.True(Math.Abs(flat[i] - decoded[i]) <= 1, $"byte {i}: {flat[i]} decoded as {decoded[i]}");
        }

        for (var i = 0; i < 16; i++)
        {
            Assert.Equal((byte)255, decoded[(i * 4) + 3]);
        }
    }

    [Case]
    public static void BC6H_output_is_byte_identical_across_encodes_and_decodes_within_the_named_tolerance()
    {
        var source = BcImages.Hdr(61, 45);

        var first = BcEncoder.EncodeBc6H(source, 61, 45);
        var second = BcEncoder.EncodeBc6H(source, 61, 45);

        Assert.True(first.AsSpan().SequenceEqual(second), "two encodes of the same pixels differ");
        Assert.Equal(BcEncoder.ByteLength(BcFormat.Bc6HUnsigned, 61, 45), first.Length);
        var psnr = BcImages.Psnr(source, BcDecoder.DecodeBc6H(first, 61, 45));
        Assert.True(psnr >= BcImages.Bc6HMinPsnrDb, $"BC6H decoded at {psnr:F2} dB, below the {BcImages.Bc6HMinPsnrDb} dB tolerance");
    }

    [Case]
    public static void BC6H_clamps_negative_infinite_and_NaN_inputs_to_finite_non_negative_values()
    {
        var source = new ushort[16 * 3];
        for (var i = 0; i < source.Length; i++)
        {
            source[i] = (i % 4) switch
            {
                0 => 0x8001, // a negative denormal
                1 => 0x7C00, // +infinity
                2 => 0x7E00, // NaN
                _ => 0x3C00, // 1.0
            };
        }

        var decoded = BcDecoder.DecodeBc6H(BcEncoder.EncodeBc6H(source, 4, 4), 4, 4);

        foreach (var value in decoded)
        {
            Assert.True(!float.IsNaN(value) && !float.IsInfinity(value) && value >= 0f, "decoded " + value);
        }
    }

    [Case]
    public static void A_flat_BC6H_block_decodes_close_to_its_value()
    {
        var source = new ushort[16 * 3];
        for (var i = 0; i < source.Length; i++)
        {
            source[i] = (i % 3) switch
            {
                0 => BcImages.FloatToHalf(0.5f),
                1 => BcImages.FloatToHalf(0.125f),
                _ => 0,
            };
        }

        var decoded = BcDecoder.DecodeBc6H(BcEncoder.EncodeBc6H(source, 4, 4), 4, 4);

        for (var i = 0; i < decoded.Length; i++)
        {
            Assert.Near(BcDecoder.HalfToSingle(source[i]), decoded[i], 0.01f, "value " + i);
        }
    }

    [Case]
    public static void A_flat_BC4_block_and_one_using_both_extremes_decode_exactly()
    {
        var flat = new byte[16 * 4];
        var extremes = new byte[16 * 4];
        for (var i = 0; i < 16; i++)
        {
            flat[i * 4] = 77;
            extremes[i * 4] = (byte)(i % 2 == 0 ? 0 : 255);
        }

        Assert.SequenceEqual(new byte[] { 77, 77, 77, 77, 77, 77, 77, 77, 77, 77, 77, 77, 77, 77, 77, 77 }, BcDecoder.DecodeBc4(BcEncoder.EncodeBc4(flat, 4, 4), 4, 4));
        var decoded = BcDecoder.DecodeBc4(BcEncoder.EncodeBc4(extremes, 4, 4), 4, 4);
        for (var i = 0; i < 16; i++)
        {
            Assert.Equal(extremes[i * 4], decoded[i]);
        }
    }
}

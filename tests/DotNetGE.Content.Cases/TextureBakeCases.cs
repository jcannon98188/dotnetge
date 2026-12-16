using System;
using System.IO;
using System.Linq;
using DotNetGE.Content.Build;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Content.Cases;

/// <summary>Baking a texture: the PNG reader, the mip chain, the baked texture format and the one block format a Target Profile gets (ADR 0017, ADR 0023).</summary>
public static class TextureBakeCases
{
    private const string TexturePath = "textures/hero.png";

    [Case]
    public static void The_PNG_reader_unfilters_every_scanline_filter_exactly()
    {
        var rgba = BcImages.Color(9, 11);

        var image = PngDecoder.Decode(PngWriter.FromRgba(rgba, 9, 11));

        Assert.Equal(9, image.Width);
        Assert.Equal(11, image.Height);
        Assert.True(image.Pixels.AsSpan().SequenceEqual(rgba), "the pixels changed through the PNG");
    }

    [Case]
    public static void The_PNG_reader_expands_RGB_gray_gray_alpha_and_palette_images_to_RGBA8()
    {
        // RGB: alpha is opaque.
        var rgb = PngDecoder.Decode(PngWriter.FromRgbDroppingAlpha(BcImages.Color(6, 6), 6, 6));
        Assert.Equal((byte)255, rgb.Pixels[3]);
        Assert.Equal(BcImages.Color(6, 6)[4], rgb.Pixels[4]);

        // Gray 8-bit: the value fills RGB.
        var gray = PngDecoder.Decode(PngWriter.Write(2, 1, PngWriter.Gray, 8, [[10, 200]]));
        Assert.SequenceEqual(new byte[] { 10, 10, 10, 255, 200, 200, 200, 255 }, gray.Pixels);

        // Gray 16-bit keeps the high byte of each sample.
        var gray16 = PngDecoder.Decode(PngWriter.Write(1, 1, PngWriter.Gray, 16, [[0x12, 0xAB]]));
        Assert.SequenceEqual(new byte[] { 0x12, 0x12, 0x12, 255 }, gray16.Pixels);

        // Gray with alpha.
        var grayAlpha = PngDecoder.Decode(PngWriter.Write(1, 2, PngWriter.GrayAlpha, 8, [[50, 60], [70, 80]]));
        Assert.SequenceEqual(new byte[] { 50, 50, 50, 60, 70, 70, 70, 80 }, grayAlpha.Pixels);

        // Palette, 2 bits per pixel: four pixels pack into one byte, first pixel in the high bits; tRNS gives the first two entries alpha.
        byte[] palette = [255, 0, 0, 0, 255, 0, 0, 0, 255];
        var indexed = PngDecoder.Decode(PngWriter.Write(3, 1, PngWriter.Palette, 2, [[0b00_01_10_00]], palette, [64, 128]));
        Assert.SequenceEqual(new byte[] { 255, 0, 0, 64, 0, 255, 0, 128, 0, 0, 255, 255 }, indexed.Pixels);
    }

    [Case]
    public static void The_PNG_reader_names_what_it_cannot_read()
    {
        var notPng = Assert.Throws<InvalidDataException>(() => PngDecoder.Decode([1, 2, 3, 4, 5, 6, 7, 8, 9]));
        Assert.True(notPng.Message.Contains("PNG", StringComparison.Ordinal), notPng.Message);

        var interlaced = PngWriter.Write(1, 1, PngWriter.Gray, 8, [[1]], interlace: 1);
        var error = Assert.Throws<InvalidDataException>(() => PngDecoder.Decode(interlaced));
        Assert.True(error.Message.Contains("interlaced", StringComparison.OrdinalIgnoreCase), error.Message);
    }

    [Case]
    public static void The_mip_chain_halves_each_side_down_to_one_pixel_and_averages_with_rounding()
    {
        var sizes = MipChain.Generate(new RgbaImage(5, 3, new byte[5 * 3 * 4])).Select(level => (level.Width, level.Height)).ToArray();
        Assert.SequenceEqual(new[] { (5, 3), (2, 1), (1, 1) }, sizes);

        byte[] pixels = [0, 0, 0, 0, 255, 255, 255, 255, 10, 20, 30, 40, 1, 2, 3, 4];
        var chain = MipChain.Generate(new RgbaImage(2, 2, pixels));

        Assert.Equal(2, chain.Count);
        Assert.SequenceEqual(new byte[] { 67, 69, 72, 75 }, chain[1].Pixels);
    }

    [Case]
    public static void A_texture_bakes_to_BC7_with_a_full_mip_chain_that_loads_and_decodes_within_tolerance()
    {
        var rgba = BcImages.Color(125, 93);
        var baked = ContentBaker.Bake(TextureRequest("win-x64", TextureCompression.BC, PngWriter.FromRgba(rgba, 125, 93)));

        var texture = LoadTexture(baked);

        Assert.Equal(BakedTextureFormat.Bc7, texture.Format);
        Assert.True(texture.IsSrgb, "colour textures are sRGB by default");
        Assert.Equal(125, texture.Width);
        Assert.Equal(93, texture.Height);
        Assert.Equal(7, texture.Mips.Count); // 125, 62, 31, 15, 7, 3, 1 by the longest side
        for (var level = 0; level < texture.Mips.Count; level++)
        {
            var width = Math.Max(1, 125 >> level);
            var height = Math.Max(1, 93 >> level);
            Assert.Equal(BcEncoder.ByteLength(BcFormat.Bc7, width, height), texture.Mips[level].Length, "mip " + level);
        }

        var decoded = BcDecoder.DecodeBc7(texture.Mips[0], 125, 93);
        var psnr = BcImages.Psnr(rgba, 4, decoded, 4, 125 * 93, 0, 1, 2, 3);
        Assert.True(psnr >= BcImages.Bc7MinPsnrDb, $"the baked texture decoded at {psnr:F2} dB, below the {BcImages.Bc7MinPsnrDb} dB tolerance");
    }

    [Case]
    public static void Re_baking_a_texture_is_byte_identical()
    {
        var png = PngWriter.FromRgba(BcImages.Color(33, 17), 33, 17);

        var first = ContentBaker.Bake(TextureRequest("win-x64", TextureCompression.BC, png));
        var second = ContentBaker.Bake(TextureRequest("win-x64", TextureCompression.BC, png));

        Assert.Equal(first.BuildId, second.BuildId);
        foreach (var (name, bytes) in first.Files)
        {
            Assert.True(bytes.AsSpan().SequenceEqual(second.Files[name]), name + " differs between two bakes of the same texture");
        }
    }

    [Case]
    public static void The_usage_of_a_texture_picks_its_block_format()
    {
        var rgba = BcImages.Normals(20, 12);
        var png = PngWriter.FromRgba(rgba, 20, 12);

        Assert.Equal(BakedTextureFormat.Bc5, LoadTexture(ContentBaker.Bake(TextureRequest("win-x64", TextureCompression.BC, png, _ => new TextureImportSettings { Usage = TextureUsage.Normal }))).Format);
        Assert.Equal(BakedTextureFormat.Bc4, LoadTexture(ContentBaker.Bake(TextureRequest("win-x64", TextureCompression.BC, png, _ => new TextureImportSettings { Usage = TextureUsage.SingleChannel }))).Format);

        var hdr = LoadTexture(ContentBaker.Bake(TextureRequest("win-x64", TextureCompression.BC, png, _ => new TextureImportSettings { Usage = TextureUsage.Hdr })));
        Assert.Equal(BakedTextureFormat.Bc6HUnsigned, hdr.Format);
        Assert.False(hdr.IsSrgb, "HDR textures hold linear values");
    }

    [Case]
    public static void A_normal_map_and_a_mask_decode_within_their_tolerances_through_the_bake()
    {
        var normals = BcImages.Normals(48, 32);
        var normalTexture = LoadTexture(ContentBaker.Bake(TextureRequest("win-x64", TextureCompression.BC, PngWriter.FromRgba(normals, 48, 32), _ => new TextureImportSettings { Usage = TextureUsage.Normal })));
        Assert.False(normalTexture.IsSrgb, "normal maps are linear");
        var psnr = BcImages.Psnr(normals, 4, BcDecoder.DecodeBc5(normalTexture.Mips[0], 48, 32), 2, 48 * 32, 0, 1);
        Assert.True(psnr >= BcImages.Bc5MinPsnrDb, $"the normal map decoded at {psnr:F2} dB");

        var mask = BcImages.Mask(48, 32);
        var maskTexture = LoadTexture(ContentBaker.Bake(TextureRequest("win-x64", TextureCompression.BC, PngWriter.FromRgba(mask, 48, 32), _ => new TextureImportSettings { Usage = TextureUsage.SingleChannel })));
        psnr = BcImages.Psnr(mask, 4, BcDecoder.DecodeBc4(maskTexture.Mips[0], 48, 32), 1, 48 * 32, 0);
        Assert.True(psnr >= BcImages.Bc4MinPsnrDb, $"the mask decoded at {psnr:F2} dB");
    }

    [Case]
    public static void With_no_compression_a_texture_stays_RGBA8_and_without_mips_when_asked()
    {
        var rgba = BcImages.Color(10, 6);
        var png = PngWriter.FromRgba(rgba, 10, 6);

        var plain = LoadTexture(ContentBaker.Bake(TextureRequest("android-arm64", TextureCompression.None, png)));
        Assert.Equal(BakedTextureFormat.Rgba8, plain.Format);
        Assert.Equal(4, plain.Mips.Count);
        Assert.True(plain.Mips[0].AsSpan().SequenceEqual(rgba), "the top level is the source, unchanged");

        var single = LoadTexture(ContentBaker.Bake(TextureRequest("android-arm64", TextureCompression.None, png, _ => new TextureImportSettings { GenerateMips = false })));
        Assert.Equal(1, single.Mips.Count);
    }

    [Case]
    public static void Each_Target_Profile_gets_exactly_one_block_format_and_the_build_id_is_shared()
    {
        var png = PngWriter.FromRgba(BcImages.Color(16, 16), 16, 16);

        var desktop = ContentBaker.Bake(TextureRequest("win-x64", TextureCompression.BC, png));
        var other = ContentBaker.Bake(TextureRequest("other-profile", TextureCompression.None, png));

        Assert.Equal(desktop.BuildId, other.BuildId);
        Assert.Equal(1, desktop.PackNames.Count);
        Assert.Equal(1, desktop.PackContents[0].Count);
        Assert.Equal(BakedTextureFormat.Bc7, LoadTexture(desktop).Format);
        Assert.Equal(BakedTextureFormat.Rgba8, LoadTexture(other).Format);
    }

    [Case]
    public static void A_texture_that_is_not_a_readable_PNG_fails_the_bake_naming_the_file()
    {
        var request = TextureRequest("win-x64", TextureCompression.BC, [1, 2, 3, 4, 5, 6, 7, 8, 9]);

        var error = Assert.Throws<BakeException>(() => ContentBaker.Bake(request));

        Assert.Equal("DNGEBK008", error.Diagnostics[0].Id);
        Assert.True(error.Diagnostics[0].Message.Contains(TexturePath, StringComparison.Ordinal) && error.Diagnostics[0].Message.Contains("PNG", StringComparison.Ordinal), error.Diagnostics[0].Message);
    }

    [Case]
    public static void A_baked_texture_that_is_cut_short_or_from_another_version_is_refused()
    {
        var baked = LoadTextureBytes(ContentBaker.Bake(TextureRequest("win-x64", TextureCompression.None, PngWriter.FromRgba(BcImages.Color(4, 4), 4, 4))));

        Assert.Throws<InvalidDataException>(() => BakedTexture.Parse(baked.AsSpan(0, baked.Length - 3).ToArray()));
        var wrongVersion = (byte[])baked.Clone();
        wrongVersion[4] = 99;
        Assert.Throws<InvalidDataException>(() => BakedTexture.Parse(wrongVersion));
        Assert.True(BakedTexture.Parse(BakedTexture.Parse(baked).ToBytes()).ToBytes().AsSpan().SequenceEqual(baked), "parsing and writing is the identity");
    }

    private static BakeRequest TextureRequest(string profile, TextureCompression compression, byte[] png, Func<ImportContext, TextureImportSettings>? settings = null)
    {
        var request = new BakeRequest { TargetProfile = profile, EngineVersion = "0.1.0", TextureCompression = compression };
        request.Sources.Add(new ContentSource(TexturePath, png, "texture"));
        request.Sets.Add(new AssetSetSource("all.set", TexturePath + "\n"));
        request.Importers.Add(new TextureImporter(settings));
        return request;
    }

    private static byte[] LoadTextureBytes(BakeResult baked)
    {
        var assets = Harness.Mounted(baked, out _);
        assets.Load(Harness.Set("all.set"));
        Harness.Settle(assets);
        Assert.True(assets.TryGet(Harness.Ref(TexturePath), out var blob), "the texture did not load");
        return blob!.Data;
    }

    private static BakedTexture LoadTexture(BakeResult baked) => BakedTexture.Parse(LoadTextureBytes(baked));
}

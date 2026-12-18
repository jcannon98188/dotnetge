using System;
using System.IO;
using System.Linq;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Content.Cases;
using DotNetGE.Platform.Headless;
using DotNetGE.Rhi;
using DotNetGE.Rhi.CommandStream;
using DotNetGE.Rhi.Null;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Graphics.Cases;

/// <summary>
/// Block-compressed textures at run time (ADR 0040): a texture or atlas baked for BC is uploaded in its block format on a Device that advertises <c>texture-compression-bc</c> and is decoded to an
/// uncompressed format on one that does not, which is the fallback the browser needs on a GPU without BC. The expected pixels are worked by hand from the BC specification or come from the
/// Content Cases' reference decoder, which shares no code with the one under test.
/// </summary>
public static class BlockTextureCases
{
    private const string TexturePath = "textures/probe.texture";

    private static readonly NullBackendOptions WithBc = new() { Features = [FeatureNames.ToName(Feature.TextureCompressionBc)] };

    // ---- the decoder, on blocks written by hand ----

    /// <summary>A BC4 block: the two endpoints then sixteen 3-bit indices, little-endian, pixel 0 in the lowest bits.</summary>
    private static byte[] Bc4Block(int e0, int e1, params int[] indices)
    {
        var block = new byte[8];
        block[0] = (byte)e0;
        block[1] = (byte)e1;
        for (var p = 0; p < indices.Length; p++)
        {
            for (var bit = 0; bit < 3; bit++)
            {
                if (((indices[p] >> bit) & 1) != 0)
                {
                    var position = 16 + (p * 3) + bit;
                    block[position >> 3] |= (byte)(1 << (position & 7));
                }
            }
        }

        return block;
    }

    /// <summary>A BC7 block in mode 6 (one subset, 7-bit endpoints with a p-bit each, 4-bit indices with the first pixel's top bit implied).</summary>
    private static byte[] Bc7Mode6Block(int[] low, int lowP, int[] high, int highP, params int[] indices)
    {
        var block = new byte[16];
        var at = 0;
        void Put(int value, int count)
        {
            for (var i = 0; i < count; i++)
            {
                if (((value >> i) & 1) != 0)
                {
                    block[at >> 3] |= (byte)(1 << (at & 7));
                }

                at++;
            }
        }

        Put(1 << 6, 7);
        for (var channel = 0; channel < 4; channel++)
        {
            Put(low[channel], 7);
            Put(high[channel], 7);
        }

        Put(lowP, 1);
        Put(highP, 1);
        for (var p = 0; p < 16; p++)
        {
            Put(p < indices.Length ? indices[p] : 0, p == 0 ? 3 : 4);
        }

        return block;
    }

    [Case]
    public static void A_BC4_block_decodes_through_its_eight_value_palette_when_the_first_endpoint_is_the_larger()
    {
        // 200 and 100 give the palette 200, 100, 185, 171, 157, 142, 128, 114 (each (a*200 + b*100) / 7 rounded down).
        var block = Bc4Block(200, 100, 0, 1, 2, 7);

        var pixels = BlockDecoder.DecodeBc4(block, 4, 4);

        var expected = new byte[16];
        Array.Fill(expected, (byte)200);
        expected[1] = 100;
        expected[2] = 185;
        expected[3] = 114;
        Assert.SequenceEqual(expected, pixels);
    }

    [Case]
    public static void A_BC4_block_decodes_through_its_six_value_palette_with_a_black_and_a_white_entry_when_the_first_endpoint_is_not_the_larger()
    {
        // 10 and 210 give the palette 10, 210, 50, 90, 130, 170, 0, 255 (the four between are (a*(5-k) + b*k) / 5), and the last two are fixed.
        var block = Bc4Block(10, 210, 2, 5, 6, 7, 3, 4);

        var pixels = BlockDecoder.DecodeBc4(block, 4, 4);

        var expected = new byte[16];
        Array.Fill(expected, (byte)10);
        expected[0] = 50;
        expected[1] = 170;
        expected[2] = 0;
        expected[3] = 255;
        expected[4] = 90;
        expected[5] = 130;
        Assert.SequenceEqual(expected, pixels);
    }

    [Case]
    public static void A_BC4_image_that_is_not_a_whole_number_of_blocks_keeps_only_the_pixels_it_has()
    {
        var block = Bc4Block(200, 100, 0, 1, 2, 7);

        var pixels = BlockDecoder.DecodeBc4(block, 3, 2);

        // Row 0 is pixels 0 to 2 of the block (200, 100, 185); row 1 is pixels 4 to 6, which all index the first endpoint.
        Assert.SequenceEqual(new byte[] { 200, 100, 185, 200, 200, 200 }, pixels);
    }

    [Case]
    public static void A_BC5_block_decodes_as_two_BC4_channels_interleaved()
    {
        var red = Bc4Block(200, 100, 0, 1, 2, 7);
        var green = Bc4Block(64, 64);
        var block = red.Concat(green).ToArray();

        var pixels = BlockDecoder.DecodeBc5(block, 4, 4);

        Assert.Equal(32, pixels.Length);
        Assert.SequenceEqual(new byte[] { 200, 64, 100, 64, 185, 64, 114, 64, 200, 64 }, pixels.Take(10));
        Assert.True(pixels.Skip(8).Where((_, i) => i % 2 == 1).All(g => g == 64), "every green value is the one endpoint 64");
    }

    [Case]
    public static void A_BC7_mode_6_block_interpolates_between_its_endpoints_with_the_four_bit_weights()
    {
        // The 7-bit endpoints (10, 20, 30, 127) with p-bit 1 are (21, 41, 61, 255) and (100, 90, 80, 0) with p-bit 0 are (200, 180, 160, 0).
        // Index 15 weighs 64/64 (the second endpoint) and index 8 weighs 34/64: (21*30 + 200*34 + 32) >> 6 = 116, (41*30 + 180*34 + 32) >> 6 = 115, (61*30 + 160*34 + 32) >> 6 = 114, (255*30 + 32) >> 6 = 120.
        var block = Bc7Mode6Block([10, 20, 30, 127], 1, [100, 90, 80, 0], 0, 0, 15, 8);

        var pixels = BlockDecoder.DecodeBc7(block, 4, 4);

        Assert.Equal(64, pixels.Length);
        Assert.SequenceEqual(new byte[] { 21, 41, 61, 255 }, pixels.Take(4));
        Assert.SequenceEqual(new byte[] { 200, 180, 160, 0 }, pixels.Skip(4).Take(4));
        Assert.SequenceEqual(new byte[] { 116, 115, 114, 120 }, pixels.Skip(8).Take(4));
        Assert.SequenceEqual(new byte[] { 21, 41, 61, 255 }, pixels.Skip(60).Take(4));
    }

    [Case]
    public static void A_BC7_block_in_a_mode_other_than_6_is_refused_and_the_message_names_the_mode()
    {
        var block = new byte[16];
        block[0] = 0x01; // mode 0: the lowest set bit is bit 0

        var exception = Assert.Throws<InvalidDataException>(() => BlockDecoder.DecodeBc7(block, 4, 4));

        Assert.True(exception.Message.Contains("mode 0", StringComparison.Ordinal), exception.Message);
    }

    // ---- a baked texture, on a Device with and without the Feature ----

    private static byte[] Baked(BakedTextureFormat format, bool srgb, int width, int height, params byte[][] mips) => new BakedTexture(format, srgb, width, height, mips).ToBytes();

    private sealed class Loaded
    {
        public required NullBackend Backend { get; init; }

        public required Device Device { get; init; }

        public required AssetService Assets { get; init; }

        public AssetStatus Status => Assets.GetStatus(AssetId.FromPath(TexturePath));

        public RecordedFrame Frame
        {
            get
            {
                Device.EndFrame();
                return Backend.LastFrame;
            }
        }
    }

    private static Loaded LoadTexture(byte[] baked, NullBackendOptions? options)
    {
        var request = new BakeRequest { TargetProfile = "win-x64", EngineVersion = "0.1.0", TextureCompression = TextureCompression.None };
        request.Importers.Add(new BakedBytesImporter("texture"));
        request.Sources.Add(new ContentSource(TexturePath, baked, "texture"));
        var area = new MemoryContentArea(0);
        foreach (var file in ContentBaker.Bake(request).Files)
        {
            area.Add(file.Key, file.Value);
        }

        var backend = new NullBackend(options);
        var device = DeviceFactory.Create(backend);
        var assets = new AssetService(area);
        assets.RegisterLoader(new TextureLoader(device));
        assets.Mount();
        assets.Load(new AssetRef<TextureAsset>(AssetId.FromPath(TexturePath)));
        BakedSprites.Settle(assets);
        return new Loaded { Backend = backend, Device = device, Assets = assets };
    }

    private static byte[] Block7(int shade) => Bc7Mode6Block([shade, 20, 30, 127], 1, [100, 90, 80, 0], 0);

    [Case]
    public static void A_BC7_texture_is_uploaded_as_blocks_when_the_Device_advertises_the_Feature()
    {
        var blocks = Block7(10).Concat(Block7(20)).Concat(Block7(30)).Concat(Block7(40)).ToArray();
        var loaded = LoadTexture(Baked(BakedTextureFormat.Bc7, true, 8, 8, blocks), WithBc);

        Assert.Equal(AssetState.Ready, loaded.Status.State);
        var frame = loaded.Frame;
        var created = frame.Of(Opcode.CreateTexture).Single();
        Assert.Equal((uint)TextureFormat.Bc7RgbaUnormSrgb, created.U32("format"));
        var write = frame.Of(Opcode.WriteTexture).Single();
        Assert.Equal(8u, write.U32("width"));
        Assert.Equal(8u, write.U32("height"));
        Assert.Equal(2u * 16, write.U32("bytesPerRow"));
        Assert.SequenceEqual(blocks, write.Bytes("data").ToArray());
    }

    [Case]
    public static void A_BC7_texture_is_decoded_to_RGBA8_when_the_Device_has_no_Feature()
    {
        // Every pixel of a block indexes its first endpoint, so a block is one colour: (r7 << 1 | 1, 41, 61, 255) for the 7-bit red 10, 20, 30, 40, which is 21, 41, 61, 81.
        var blocks = Block7(10).Concat(Block7(20)).Concat(Block7(30)).Concat(Block7(40)).ToArray();
        var loaded = LoadTexture(Baked(BakedTextureFormat.Bc7, true, 8, 8, blocks), null);

        Assert.Equal(AssetState.Ready, loaded.Status.State);
        var frame = loaded.Frame;
        Assert.Equal((uint)TextureFormat.Rgba8UnormSrgb, frame.Of(Opcode.CreateTexture).Single().U32("format"));
        var write = frame.Of(Opcode.WriteTexture).Single();
        Assert.Equal(8u * 4, write.U32("bytesPerRow"));
        var data = write.Bytes("data").ToArray();
        Assert.Equal(8 * 8 * 4, data.Length);
        var redOfBlock = new[] { 21, 41, 61, 81 };
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                var at = ((y * 8) + x) * 4;
                var block = ((y / 4) * 2) + (x / 4);
                Assert.SequenceEqual(new byte[] { (byte)redOfBlock[block], 41, 61, 255 }, data.Skip(at).Take(4));
            }
        }
    }

    [Case]
    public static void A_BC7_texture_whose_size_is_not_a_whole_number_of_blocks_is_decoded_even_where_the_Feature_is_there()
    {
        // 6x6 is 2x2 blocks. A BC texture must be whole blocks at its top level, so it is uploaded as RGBA8 and keeps its 6x6 size.
        var blocks = Block7(10).Concat(Block7(20)).Concat(Block7(30)).Concat(Block7(40)).ToArray();
        var loaded = LoadTexture(Baked(BakedTextureFormat.Bc7, false, 6, 6, blocks), WithBc);

        Assert.Equal(AssetState.Ready, loaded.Status.State);
        var frame = loaded.Frame;
        var created = frame.Of(Opcode.CreateTexture).Single();
        Assert.Equal((uint)TextureFormat.Rgba8Unorm, created.U32("format"));
        Assert.Equal(6u, created.U32("width"));
        var write = frame.Of(Opcode.WriteTexture).Single();
        Assert.Equal(6u * 4, write.U32("bytesPerRow"));
        var data = write.Bytes("data").ToArray();
        Assert.Equal(6 * 6 * 4, data.Length);
        // Pixel (5, 5) is in the second block of the second row of blocks, whose red endpoint is 40: (40 << 1) | 1 = 81.
        Assert.SequenceEqual(new byte[] { 81, 41, 61, 255 }, data.Skip(((5 * 6) + 5) * 4).Take(4));
    }

    [Case]
    public static void A_BC4_texture_is_a_single_channel_block_texture_or_an_R8_texture_and_a_BC5_one_a_two_channel_one()
    {
        var bc4 = Bc4Block(200, 100, 0, 1, 2, 7);
        var bc5 = bc4.Concat(Bc4Block(64, 64)).ToArray();

        var blockRed = LoadTexture(Baked(BakedTextureFormat.Bc4, false, 4, 4, bc4), WithBc).Frame;
        var plainRed = LoadTexture(Baked(BakedTextureFormat.Bc4, false, 4, 4, bc4), null).Frame;
        var blockRg = LoadTexture(Baked(BakedTextureFormat.Bc5, false, 4, 4, bc5), WithBc).Frame;
        var plainRg = LoadTexture(Baked(BakedTextureFormat.Bc5, false, 4, 4, bc5), null).Frame;

        Assert.Equal((uint)TextureFormat.Bc4RUnorm, blockRed.Of(Opcode.CreateTexture).Single().U32("format"));
        Assert.Equal(8u, blockRed.Of(Opcode.WriteTexture).Single().U32("bytesPerRow"));
        Assert.Equal((uint)TextureFormat.R8Unorm, plainRed.Of(Opcode.CreateTexture).Single().U32("format"));
        Assert.Equal(4u, plainRed.Of(Opcode.WriteTexture).Single().U32("bytesPerRow"));
        Assert.SequenceEqual(BcDecoder.DecodeBc4(bc4, 4, 4), plainRed.Of(Opcode.WriteTexture).Single().Bytes("data").ToArray());
        Assert.Equal((uint)TextureFormat.Bc5RgUnorm, blockRg.Of(Opcode.CreateTexture).Single().U32("format"));
        Assert.Equal(16u, blockRg.Of(Opcode.WriteTexture).Single().U32("bytesPerRow"));
        Assert.Equal((uint)TextureFormat.Rg8Unorm, plainRg.Of(Opcode.CreateTexture).Single().U32("format"));
        Assert.Equal(8u, plainRg.Of(Opcode.WriteTexture).Single().U32("bytesPerRow"));
        Assert.SequenceEqual(BcDecoder.DecodeBc5(bc5, 4, 4), plainRg.Of(Opcode.WriteTexture).Single().Bytes("data").ToArray());
    }

    [Case]
    public static void A_texture_baked_as_BC6H_fails_to_load_and_names_the_format_whether_or_not_the_Device_has_BC()
    {
        var baked = Baked(BakedTextureFormat.Bc6HUnsigned, false, 4, 4, new byte[16]);

        foreach (var options in new NullBackendOptions?[] { null, WithBc })
        {
            var status = LoadTexture(baked, options).Status;

            Assert.Equal(AssetState.Failed, status.State);
            Assert.True(status.Message.Contains("BC6H", StringComparison.Ordinal), status.Message);
        }
    }

    [Case]
    public static void A_BC_texture_whose_level_is_not_the_length_its_blocks_take_fails_to_load()
    {
        var baked = Baked(BakedTextureFormat.Bc7, false, 8, 8, new byte[64]);
        var cut = new byte[baked.Length - 16];
        Array.Copy(baked, cut, cut.Length);
        cut[20] = 48; // the level's length, a u32 at byte 20, now says three blocks

        var status = LoadTexture(cut, WithBc).Status;

        Assert.Equal(AssetState.Failed, status.State);
        Assert.True(status.Message.Contains("48", StringComparison.Ordinal) && status.Message.Contains("64", StringComparison.Ordinal), status.Message);
    }

    // ---- an atlas, through the real bake ----

    private static MemoryFiles Images() => new MemoryFiles().AddPng("sprites/a.png", 20, 12, 1).AddPng("sprites/b.png", 9, 17, 2);

    private const string AtlasText = "{ \"images\": [\"sprites/\"] }";

    [Case]
    public static void An_atlas_baked_for_BC_is_uploaded_in_block_form_when_the_Device_advertises_the_Feature()
    {
        var rig = SpriteRig.Load(AtlasText, TextureCompression.BC, Images(), WithBc);

        Assert.Equal(AssetState.Ready, rig.Assets.GetStatus(AssetId.FromPath(SpriteRig.AtlasPath)).State);
        rig.Device.EndFrame();
        var frame = rig.Backend.LastFrame;
        var created = frame.Of(Opcode.CreateTexture)[0];
        Assert.Equal((uint)TextureFormat.Bc7RgbaUnormSrgb, created.U32("format"));
        var writes = frame.Of(Opcode.WriteTexture);
        Assert.Equal((int)created.U32("mipLevels"), writes.Count);
        for (var level = 0; level < writes.Count; level++)
        {
            var width = Math.Max(1u, created.U32("width") >> level);
            var height = Math.Max(1u, created.U32("height") >> level);
            var perRow = (width + 3) / 4 * 16;
            Assert.Equal(perRow, writes[level].U32("bytesPerRow"));
            Assert.Equal((int)(perRow * ((height + 3) / 4)), writes[level].Bytes("data").Length);
        }
    }

    [Case]
    public static void An_atlas_baked_for_BC_is_decoded_to_RGBA8_when_the_Device_has_no_Feature_and_every_level_is_what_the_reference_decoder_reads()
    {
        var blockFrame = BlockFrame(SpriteRig.Load(AtlasText, TextureCompression.BC, Images(), WithBc));
        var plain = SpriteRig.Load(AtlasText, TextureCompression.BC, Images());

        Assert.Equal(AssetState.Ready, plain.Assets.GetStatus(AssetId.FromPath(SpriteRig.AtlasPath)).State);
        plain.Device.EndFrame();
        var frame = plain.Backend.LastFrame;
        var created = frame.Of(Opcode.CreateTexture)[0];
        Assert.Equal((uint)TextureFormat.Rgba8UnormSrgb, created.U32("format"));
        var writes = frame.Of(Opcode.WriteTexture);
        var blocks = blockFrame.Of(Opcode.WriteTexture);
        Assert.Equal(blocks.Count, writes.Count);
        for (var level = 0; level < writes.Count; level++)
        {
            var width = (int)Math.Max(1u, created.U32("width") >> level);
            var height = (int)Math.Max(1u, created.U32("height") >> level);
            Assert.Equal((uint)width * 4, writes[level].U32("bytesPerRow"));
            Assert.SequenceEqual(BcDecoder.DecodeBc7(blocks[level].Bytes("data").ToArray(), width, height), writes[level].Bytes("data").ToArray(), "level " + level);
        }
    }

    private static RecordedFrame BlockFrame(SpriteRig rig)
    {
        rig.Device.EndFrame();
        return rig.Backend.LastFrame;
    }

    // ---- a model, through the real bake ----

    private const string ModelPath = "models/quad.gltf";

    private static byte[] PaintedQuad(out MemoryFiles files)
    {
        files = new MemoryFiles().AddPng("models/albedo.png", 4, 4, 1).AddPng("models/normal.png", 4, 4, 2).AddPng("models/orm.png", 4, 4, 3).AddPng("models/glow.png", 8, 8, 4);
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var normal = b.Floats(GltfBuilder.QuadNormals, "VEC3");
        var uv = b.Floats(GltfBuilder.QuadUvs, "VEC2");
        var albedo = b.Texture(b.ImageFile("albedo.png"));
        var normalMap = b.Texture(b.ImageFile("normal.png"));
        var orm = b.Texture(b.ImageFile("orm.png"));
        var glow = b.Texture(b.ImageFile("glow.png"));
        var material = b.Material(
            "Painted",
            $"\"pbrMetallicRoughness\":{{\"baseColorTexture\":{{\"index\":{albedo}}},\"metallicRoughnessTexture\":{{\"index\":{orm}}}}},\"normalTexture\":{{\"index\":{normalMap},\"scale\":0.5}},\"emissiveTexture\":{{\"index\":{glow}}}");
        b.Mesh("Quad", GltfBuilder.Primitive(position, normal, uv, indices: b.Indices16(GltfBuilder.QuadIndices), material: material));
        return b.ToGltf();
    }

    private static RecordedFrame LoadModel(NullBackendOptions? options)
    {
        var model = PaintedQuad(out var files);
        var backend = new NullBackend(options);
        var models = BakedModels.Load(DeviceFactory.Create(backend), backend, ModelPath, model, files, TextureCompression.BC);
        Assert.Equal(AssetState.Ready, models.Assets.GetStatus(AssetId.FromPath(ModelPath, "materials/Painted")).State);
        models.Device.EndFrame();
        return backend.LastFrame;
    }

    [Case]
    public static void A_model_baked_for_BC_keeps_a_block_format_per_texture_kind_when_the_Device_advertises_the_Feature()
    {
        var frame = LoadModel(WithBc);

        var formats = frame.Of(Opcode.CreateTexture).Select(c => (TextureFormat)c.U32("format")).OrderBy(f => f).ToArray();
        Assert.SequenceEqual(new[] { TextureFormat.Bc5RgUnorm, TextureFormat.Bc7RgbaUnorm, TextureFormat.Bc7RgbaUnormSrgb, TextureFormat.Bc7RgbaUnormSrgb }.OrderBy(f => f), formats);
        // Three levels for each 4x4 texture and four for the 8x8 one, all of them whole blocks or a mip that reaches the edge.
        Assert.Equal(3 + 3 + 3 + 4, frame.Of(Opcode.WriteTexture).Count);
    }

    [Case]
    public static void A_model_baked_for_BC_falls_back_to_RGBA8_and_RG8_when_the_Device_has_no_Feature()
    {
        var frame = LoadModel(null);

        var formats = frame.Of(Opcode.CreateTexture).Select(c => (TextureFormat)c.U32("format")).OrderBy(f => f).ToArray();
        Assert.SequenceEqual(new[] { TextureFormat.Rg8Unorm, TextureFormat.Rgba8Unorm, TextureFormat.Rgba8UnormSrgb, TextureFormat.Rgba8UnormSrgb }.OrderBy(f => f), formats);
        Assert.Equal(3 + 3 + 3 + 4, frame.Of(Opcode.WriteTexture).Count);
    }
}

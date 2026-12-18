using System;
using System.Linq;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The BC formats the Backends sample (ADR 0040): four 4x4 textures made of one hand-built block each, BC1, BC3, BC5 and BC7 (mode 6, the one the baker writes), each drawn as a 16x16 cell with a nearest sampler,
/// so a texel of a texture is a 4x4 square of the picture. The blocks are built here from the layouts of the D3D11 functional specification's BC chapters and the pictures they must make are literals in
/// <see cref="BlockTextureCases"/>: a Backend cannot pass by agreeing with a golden that was made from a wrong block.
/// </summary>
internal sealed class BlockTextureScene : Scene
{
    /// <summary>The width of a cell, which is also the height of the picture.</summary>
    public const int Cell = 16;

    public BlockTextureScene()
        : base("bc-textures", "bc_textures.wgsl", Cell * 4, Cell, new Rgba(0, 0, 0, 255))
    {
    }

    /// <summary>The Feature a Device needs to sample these textures as blocks.</summary>
    public static readonly string FeatureName = FeatureNames.ToName(DotNetGE.Rhi.Feature.TextureCompressionBc);

    /// <summary>The block of the BC1 texture: red and blue as 5:6:5 endpoints, a row of each endpoint pattern, and a last row of the two colours between them.</summary>
    public static byte[] Bc1Block() => [0x00, 0xF8, 0x1F, 0x00, 0x44, 0x11, 0x50, 0xEE];

    /// <summary>
    /// The block of the BC3 texture: alpha endpoints 255 and 0 with the top two rows at the first and the bottom two at the second, then green and yellow endpoints with every other column at the second.
    /// </summary>
    public static byte[] Bc3Block()
    {
        var alpha = Bc4Block(255, 0, (x, y) => y < 2 ? 0 : 1);
        byte[] colors = [0xE0, 0x07, 0xE0, 0xFF, 0x44, 0x44, 0x44, 0x44];
        return [.. alpha, .. colors];
    }

    /// <summary>The block of the BC5 texture: red 64 and 192 by column and green 32 and 224 by row.</summary>
    public static byte[] Bc5Block() => [.. Bc4Block(64, 192, (x, _) => x & 1), .. Bc4Block(32, 224, (_, y) => y < 2 ? 0 : 1)];

    /// <summary>
    /// The block of the BC7 texture, in mode 6: the endpoints (201, 101, 41, 255) and (61, 121, 221, 21), a checkerboard of the two in the top three rows and the interpolation index 8 along the bottom row.
    /// </summary>
    public static byte[] Bc7Block()
    {
        var bits = new BitWriter(16);
        bits.Write(0b1000000, 7); // six zero bits and the one that ends the unary mode, which is mode 6.
        int[] low = [100, 50, 20, 127];
        int[] high = [30, 60, 110, 10];
        for (var channel = 0; channel < 4; channel++)
        {
            bits.Write(low[channel], 7);
            bits.Write(high[channel], 7);
        }

        bits.Write(1, 1); // both endpoints' shared lowest bit is 1, so an endpoint is (7 bits << 1) | 1.
        bits.Write(1, 1);
        for (var y = 0; y < 4; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                var index = y == 3 ? 8 : ((x + y) & 1) == 0 ? 0 : 15;
                bits.Write(index, x == 0 && y == 0 ? 3 : 4); // the first index's top bit is implied zero.
            }
        }

        return bits.Bytes;
    }

    /// <inheritdoc />
    public override byte[] Render(ImageContext context)
    {
        var device = context.Device;
        Assert.True(device.Features.Contains(FeatureName), $"{Name}: the Device does not have {FeatureName}; the caller should have skipped.");

        var module = device.CreateShaderModule(new ShaderModuleDescriptor(device.ShaderFormat, Shaders.Module(Shader, device.ShaderFormat)));
        var layoutHandle = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor(
        [
            new BindGroupLayoutEntry(0, ShaderStage.Fragment, BindingKind.SampledTexture),
            new BindGroupLayoutEntry(1, ShaderStage.Fragment, BindingKind.SampledTexture),
            new BindGroupLayoutEntry(2, ShaderStage.Fragment, BindingKind.SampledTexture),
            new BindGroupLayoutEntry(3, ShaderStage.Fragment, BindingKind.SampledTexture),
            new BindGroupLayoutEntry(4, ShaderStage.Fragment, BindingKind.Sampler),
        ]));
        var pipelineLayout = device.CreatePipelineLayout(new PipelineLayoutDescriptor([layoutHandle]));
        var pipeline = device.CreateRenderPipeline(new RenderPipelineDescriptor(pipelineLayout, new ProgrammableStage(module, "vs"))
        {
            Fragment = new ProgrammableStage(module, "fs"),
            ColorFormats = [TextureFormat.Rgba8Unorm],
        });

        var bind = device.CreateBindGroup(new BindGroupDescriptor(layoutHandle,
        [
            BindGroupEntry.ForTexture(0, Upload(device, TextureFormat.Bc1RgbaUnorm, Bc1Block())),
            BindGroupEntry.ForTexture(1, Upload(device, TextureFormat.Bc3RgbaUnorm, Bc3Block())),
            BindGroupEntry.ForTexture(2, Upload(device, TextureFormat.Bc5RgUnorm, Bc5Block())),
            BindGroupEntry.ForTexture(3, Upload(device, TextureFormat.Bc7RgbaUnorm, Bc7Block())),
            BindGroupEntry.ForSampler(4, device.CreateSampler(new SamplerDescriptor())),
        ]));

        var target = device.CreateTexture(new TextureDescriptor((uint)Width, (uint)Height, TextureFormat.Rgba8Unorm, TextureUsage.RenderAttachment | TextureUsage.CopySrc));
        var encoder = device.CreateCommandEncoder();
        var pass = encoder.BeginRenderPass(new RenderPassDescriptor([new RenderPassColorAttachment(target, LoadOp.Clear, StoreOp.Store, new Color(0, 0, 0, 1))]));
        pass.SetPipeline(pipeline);
        pass.SetBindGroup(0, bind, []);
        pass.Draw(3, 1, 0, 0);
        pass.End();
        encoder.Finish();
        device.Queue.Submit(encoder);
        return ReadBack(device, target);
    }

    private static TextureHandle Upload(Device device, TextureFormat format, byte[] block)
    {
        var texture = device.CreateTexture(new TextureDescriptor(4, 4, format, TextureUsage.TextureBinding | TextureUsage.CopyDst));
        device.Queue.WriteTexture(texture, new TextureWriteRegion(0, 0, 0, 4, 4, (uint)TextureFormats.RowBytes(format, 4)), block);
        return texture;
    }

    /// <summary>A BC4 block: the two endpoints, then a 3-bit index per texel, texel (0, 0) in the lowest bits and rows after rows.</summary>
    private static byte[] Bc4Block(int e0, int e1, Func<int, int, int> index)
    {
        var bits = new BitWriter(8);
        bits.Write(e0, 8);
        bits.Write(e1, 8);
        for (var y = 0; y < 4; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                bits.Write(index(x, y), 3);
            }
        }

        return bits.Bytes;
    }

    /// <summary>Writes fields of bits into bytes, least significant bit of each field first, as the BC specifications lay their blocks out.</summary>
    private sealed class BitWriter
    {
        private int _at;

        public BitWriter(int bytes) => Bytes = new byte[bytes];

        public byte[] Bytes { get; }

        public void Write(int value, int count)
        {
            for (var i = 0; i < count; i++)
            {
                if (((value >> i) & 1) != 0)
                {
                    Bytes[_at >> 3] |= (byte)(1 << (_at & 7));
                }

                _at++;
            }
        }
    }
}

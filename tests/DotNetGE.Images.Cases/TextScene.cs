using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using DotNetGE.Ecs;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;
using DotNetGE.Text.Atlas;
using DotNetGE.Text.Fonts;
using DotNetGE.Text.Layout;
using DotNetGE.Text.Rasterization;

namespace DotNetGE.Images.Cases;

/// <summary>Lato Regular for the text scenes, found in the Oracle cache like the fonts of the rendering Cases (ADR 0020).</summary>
internal sealed class SceneFonts : IFontProvider
{
    public const ulong Lato = 1;

    private static readonly Lazy<FontFace> s_lato = new(() =>
    {
        var directory = OracleCache.Require("font-lato-regular");
        return FontFace.Parse(File.ReadAllBytes(Path.Combine(directory, "Lato-Regular.ttf")));
    });

    public FontFace Face => s_lato.Value;

    public FontFace? GetFont(ulong font) => font == Lato ? s_lato.Value : null;
}

/// <summary>
/// A scene of laid out text drawn from a Glyph Atlas page (ADR 0015): the layout comes from the cached layout Service, the glyphs from the atlas on demand, and the shader
/// composites the glyph quads itself because the RHI has no blend state yet.
/// </summary>
internal sealed class TextScene : Scene
{
    private readonly AtlasMode _mode;

    public TextScene(string name, AtlasMode mode, int width, int height, Rgba background, string text, TextStyle style, float constraint, TextSpan[] spans, float originX, float originY)
        : base(name, "text.wgsl", width, height, background)
    {
        _mode = mode;
        Text = text;
        Style = style;
        Constraint = constraint;
        Spans = spans;
        OriginX = originX;
        OriginY = originY;
    }

    public string Text { get; }

    public TextStyle Style { get; }

    public float Constraint { get; }

    public TextSpan[] Spans { get; }

    public float OriginX { get; }

    public float OriginY { get; }

    public AtlasMode Mode => _mode;

    /// <summary>The distance range of the fields, in pixels of their generation size.</summary>
    public const double FieldRange = MtsdfGenerator.DefaultRange;

    /// <summary>Opens a session that keeps its atlas between renders, so a Case can release pages and draw again.</summary>
    public TextSession Open() => new(this);

    /// <inheritdoc />
    public override byte[] Render(ImageContext context)
    {
        using var session = Open();
        return session.Render(context);
    }
}

/// <summary>The state of a text scene between Frames: a World that holds the text, the layout Service, the atlas and the quads of the last Frame.</summary>
internal sealed class TextSession : IDisposable
{
    private readonly TextScene _scene;
    private readonly World _world = new();
    private readonly SceneFonts _fonts = new();

    public TextSession(TextScene scene)
    {
        _scene = scene;
        Service = new TextLayoutService(_world.Text, _fonts);
        Handle = _world.Text.Create(scene.Text, scene.Spans);
        var source = new OutlineGlyphSource(font => font == (int)SceneFonts.Lato ? _fonts.Face : null);
        Atlas = new GlyphAtlas(scene.Mode, source, pageSize: 512, padding: scene.Mode == AtlasMode.Bitmap ? 1 : 4, budgetPixelsPerFrame: 1 << 22);
    }

    public TextLayoutService Service { get; }

    public TextHandle Handle { get; }

    public GlyphAtlas Atlas { get; }

    public SceneFonts Fonts => _fonts;

    /// <summary>The quads of the last <see cref="Render"/>.</summary>
    public List<GlyphQuad> Quads { get; } = [];

    public TextLayout Layout => Service.Layout(Handle, _scene.Style, _scene.Constraint);

    /// <summary>Lays the text out, fills the atlas for it over as many Frames as the budget needs and draws it; returns tightly packed Rgba8 rows, the first row at the top.</summary>
    public byte[] Render(ImageContext context)
    {
        var layout = Layout;
        for (var frame = 0; frame < 100; frame++)
        {
            Atlas.BeginFrame();
            Quads.Clear();
            if (TextQuads.Build(layout, Atlas, _scene.OriginX, _scene.OriginY, Quads) == 0)
            {
                break;
            }

            Atlas.Generate();
        }

        Assert.Equal(0, Atlas.PendingCount, _scene.Name + ": the atlas still has glyphs to generate.");
        Assert.Equal(1, Atlas.Pages.Count, _scene.Name + ": the scene is meant to fit one atlas page.");
        var page = Atlas.Pages[0];
        Atlas.TakeUploads();

        var device = context.Device;
        var spirv = Shaders.Spirv("text.wgsl");
        var module = device.CreateShaderModule(new ShaderModuleDescriptor(ShaderFormat.SpirV, spirv));
        var layoutHandle = device.CreateBindGroupLayout(new BindGroupLayoutDescriptor(
        [
            new BindGroupLayoutEntry(0, ShaderStage.Fragment, BindingKind.UniformBuffer),
            new BindGroupLayoutEntry(1, ShaderStage.Fragment, BindingKind.ReadOnlyStorageBuffer),
            new BindGroupLayoutEntry(2, ShaderStage.Fragment, BindingKind.SampledTexture),
        ]));
        var pipelineLayout = device.CreatePipelineLayout(new PipelineLayoutDescriptor([layoutHandle]));
        var pipeline = device.CreateRenderPipeline(new RenderPipelineDescriptor(pipelineLayout, new ProgrammableStage(module, "vs"))
        {
            Fragment = new ProgrammableStage(module, _scene.Mode == AtlasMode.Bitmap ? "fs_bitmap" : "fs_mtsdf"),
            ColorFormats = [TextureFormat.Rgba8Unorm],
        });

        var format = _scene.Mode == AtlasMode.Bitmap ? TextureFormat.R8Unorm : TextureFormat.Rgba8Unorm;
        var pageTexture = device.CreateTexture(new TextureDescriptor((uint)page.Size, (uint)page.Size, format, TextureUsage.TextureBinding | TextureUsage.CopyDst));
        device.Queue.WriteTexture(pageTexture, new TextureWriteRegion(0, 0, 0, (uint)page.Size, (uint)page.Size, (uint)(page.Size * page.BytesPerPixel)), page.Pixels!);

        var quadBytes = PackQuads(Quads);
        var quadBuffer = device.CreateBuffer(new BufferDescriptor((ulong)Math.Max(quadBytes.Length, 48), BufferUsage.Storage | BufferUsage.CopyDst));
        if (quadBytes.Length > 0)
        {
            device.Queue.WriteBuffer(quadBuffer, 0, quadBytes);
        }

        var viewBytes = PackView(_scene, Quads.Count);
        var viewBuffer = device.CreateBuffer(new BufferDescriptor((ulong)viewBytes.Length, BufferUsage.Uniform | BufferUsage.CopyDst));
        device.Queue.WriteBuffer(viewBuffer, 0, viewBytes);

        var bindGroup = device.CreateBindGroup(new BindGroupDescriptor(layoutHandle,
        [
            BindGroupEntry.ForBuffer(0, viewBuffer, 0, (ulong)viewBytes.Length),
            BindGroupEntry.ForBuffer(1, quadBuffer, 0, (ulong)Math.Max(quadBytes.Length, 48)),
            BindGroupEntry.ForTexture(2, pageTexture),
        ]));

        var target = device.CreateTexture(new TextureDescriptor((uint)_scene.Width, (uint)_scene.Height, TextureFormat.Rgba8Unorm, TextureUsage.RenderAttachment | TextureUsage.CopySrc));
        var encoder = device.CreateCommandEncoder();
        var pass = encoder.BeginRenderPass(new RenderPassDescriptor([new RenderPassColorAttachment(target, LoadOp.Clear, StoreOp.Store, new Color(0, 0, 0, 1))]));
        pass.SetPipeline(pipeline);
        pass.SetBindGroup(0, bindGroup, []);
        pass.Draw(3, 1, 0, 0);
        pass.End();
        encoder.Finish();
        device.Queue.Submit(encoder);

        var readback = device.Queue.ReadTexture(target, 0);
        for (var frame = 0; frame < 600 && !readback.IsComplete; frame++)
        {
            if (readback.IsFailed)
            {
                break;
            }

            device.EndFrame();
            if (!readback.IsComplete)
            {
                System.Threading.Thread.Sleep(1);
            }
        }

        var diagnostics = string.Join(" | ", device.TakeDiagnostics());
        Assert.True(readback.IsComplete, $"{_scene.Name}: the readback did not complete. Diagnostics: {diagnostics}");
        Assert.True(diagnostics.Length == 0, $"{_scene.Name}: the Device reported: {diagnostics}");
        return readback.Data.ToArray();
    }

    public void Dispose() => _world.Dispose();

    private static byte[] PackQuads(List<GlyphQuad> quads)
    {
        var bytes = new byte[quads.Count * 48];
        for (var i = 0; i < quads.Count; i++)
        {
            var q = quads[i];
            var o = i * 48;
            WriteFloats(bytes, o, q.X0, q.Y0, q.X1, q.Y1);
            WriteFloats(bytes, o + 16, q.TexX, q.TexY, q.TexWidth, q.TexHeight);
            WriteFloats(bytes, o + 32, ((q.Color >> 24) & 255) / 255f, ((q.Color >> 16) & 255) / 255f, ((q.Color >> 8) & 255) / 255f, (q.Color & 255) / 255f);
        }

        return bytes;
    }

    private static byte[] PackView(TextScene scene, int count)
    {
        var bytes = new byte[48];
        WriteFloats(bytes, 0, scene.Width, scene.Height);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), (uint)count);
        WriteFloats(bytes, 16, scene.Background.R / 255f, scene.Background.G / 255f, scene.Background.B / 255f, scene.Background.A / 255f);
        WriteFloats(bytes, 32, (float)TextScene.FieldRange, 0, 0, 0);
        return bytes;
    }

    private static void WriteFloats(byte[] bytes, int offset, params float[] values)
    {
        for (var i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(offset + (i * 4)), values[i]);
        }
    }
}

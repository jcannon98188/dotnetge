using System;
using DotNetGE.Ecs;
using DotNetGE.Graphics;
using DotNetGE.Hosting;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;
using DotNetGE.Text.Atlas;
using DotNetGE.Text.Layout;

namespace DotNetGE.Images.Cases;

/// <summary>One texel as 8-bit channels.</summary>
internal readonly record struct Rgba(byte R, byte G, byte B, byte A)
{
    /// <inheritdoc />
    public override string ToString() => $"({R}, {G}, {B}, {A})";
}

/// <summary>A picture the image Cases render: a WGSL shader with a <c>vs</c> and an <c>fs</c> entry point, drawn as three vertices over a cleared target.</summary>
internal class Scene
{
    public Scene(string name, string shader, int width, int height, Rgba background)
    {
        Name = name;
        Shader = shader;
        Width = width;
        Height = height;
        Background = background;
    }

    /// <summary>The scene's name: the golden's file name and the prefix of its tolerance names.</summary>
    public string Name { get; }

    /// <summary>The WGSL file under <c>shaders</c>.</summary>
    public string Shader { get; }

    public int Width { get; }

    public int Height { get; }

    /// <summary>The clear color of the target.</summary>
    public Rgba Background { get; }

    /// <summary>Renders the scene with the shader compiled from <see cref="Shader"/> by our Shader Compiler.</summary>
    public virtual byte[] Render(ImageContext context) => Render(context, Shaders.Module(Shader, context.Format));

    /// <summary>Renders the scene with the given module, in the format of the context's Backend (which must carry <c>vs</c> and <c>fs</c>) and returns tightly packed Rgba8 rows, the first row at the top.</summary>
    public byte[] Render(ImageContext context, ReadOnlyMemory<byte> spirv) => Render(context, spirv, spirv);

    /// <summary>Renders the scene with a vertex module carrying <c>vs</c> and a fragment module carrying <c>fs</c>, as Tint emits them (one entry point per module).</summary>
    public byte[] Render(ImageContext context, ReadOnlyMemory<byte> vertexSpirv, ReadOnlyMemory<byte> fragmentSpirv)
    {
        var device = context.Device;
        var vertexModule = device.CreateShaderModule(new ShaderModuleDescriptor(context.Format, vertexSpirv));
        var fragmentModule = vertexSpirv.Equals(fragmentSpirv) ? vertexModule : device.CreateShaderModule(new ShaderModuleDescriptor(context.Format, fragmentSpirv));
        var layout = device.CreatePipelineLayout(new PipelineLayoutDescriptor([]));
        var pipeline = device.CreateRenderPipeline(new RenderPipelineDescriptor(layout, new ProgrammableStage(vertexModule, "vs"))
        {
            Fragment = new ProgrammableStage(fragmentModule, "fs"),
            ColorFormats = [TextureFormat.Rgba8Unorm],
        });
        var target = device.CreateTexture(new TextureDescriptor((uint)Width, (uint)Height, TextureFormat.Rgba8Unorm, TextureUsage.RenderAttachment | TextureUsage.CopySrc));

        var clear = new Color(Background.R / 255f, Background.G / 255f, Background.B / 255f, Background.A / 255f);
        var encoder = device.CreateCommandEncoder();
        var pass = encoder.BeginRenderPass(new RenderPassDescriptor([new RenderPassColorAttachment(target, LoadOp.Clear, StoreOp.Store, clear)]));
        pass.SetPipeline(pipeline);
        pass.Draw(3, 1, 0, 0);
        pass.End();
        encoder.Finish();
        device.Queue.Submit(encoder);
        return ReadBack(device, target);
    }

    /// <summary>Reads the target back as tightly packed Rgba8 rows, the first row at the top, after ending frames until the Backend has the pixels; fails the Case if it never does or the Device reported anything.</summary>
    protected byte[] ReadBack(Device device, TextureHandle target) => Complete(device, device.Queue.ReadTexture(target, 0));

    /// <summary>
    /// Begins a Frame of the Graphics Service (ADR 0008) over the Device with an offscreen backbuffer of the scene's size and <paramref name="format"/>, which is not cleared (the scene's own pass clears it).
    /// The Renderers draw into <see cref="GraphicsService.Backbuffer"/> with encoders from <see cref="GraphicsService.CreateCommandEncoder"/>, and <see cref="ReadBack(GraphicsService)"/> ends the Frame.
    /// </summary>
    protected GraphicsService BeginFrame(Device device, TextureFormat format)
    {
        var graphics = new GraphicsService(device, new GraphicsOptions { PresentToSurface = false, OffscreenFormat = format, ClearColor = null });
        graphics.BeginRender(new FrameRequest(TimeSpan.Zero, new SurfaceDescription(Width, Height, 1f, 1)));
        Assert.True(graphics.HasBackbuffer && graphics.BackbufferWidth == (uint)Width && graphics.BackbufferHeight == (uint)Height, $"{Name}: the Graphics Service gave no backbuffer of {Width} by {Height}");
        return graphics;
    }

    /// <summary>Submits what the Renderers recorded in order, ends the Service's Frame and reads the backbuffer back (see <see cref="ReadBack(Device, TextureHandle)"/>).</summary>
    protected byte[] ReadBack(GraphicsService graphics)
    {
        graphics.SubmitFinished();
        var readback = graphics.Device.Queue.ReadTexture(graphics.Backbuffer, 0);
        graphics.EndRender();
        return Complete(graphics.Device, readback);
    }

    private byte[] Complete(Device device, Readback readback)
    {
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
        Assert.True(readback.IsComplete, $"{Name}: the readback did not complete. Diagnostics: {diagnostics}");
        Assert.True(diagnostics.Length == 0, $"{Name}: the Device reported: {diagnostics}");
        return readback.Data.ToArray();
    }
}

/// <summary>The scenes of the image Cases.</summary>
internal static class Scenes
{
    /// <summary>The triangle's flat color.</summary>
    public static readonly Rgba TriangleColor = new(255, 0, 0, 255);

    /// <summary>The target's clear color.</summary>
    public static readonly Rgba BackgroundColor = new(0, 0, 255, 255);

    /// <summary>A flat red triangle, apex up, over a blue 64 by 64 target.</summary>
    public static readonly Scene Triangle = new("triangle", "triangle.wgsl", 64, 64, BackgroundColor);

    /// <summary>The triangle with a red, green and blue corner, so the fragment stage receives interpolated colors, over a dark gray 64 by 64 target.</summary>
    public static readonly Scene ColoredTriangle = new("colored-triangle", "colored_triangle.wgsl", 64, 64, new Rgba(26, 26, 26, 255));

    /// <summary>The 2D Renderer's sprite scene on a 128 by 64 target: see <see cref="SpriteScene"/>.</summary>
    public static readonly SpriteScene Sprites = new();

    /// <summary>The 3D Renderer's PBR scene with a sun that casts no shadow, on a 160 by 120 target: see <see cref="PbrScene"/>.</summary>
    public static readonly PbrScene Pbr = new("pbr", shadows: false);

    /// <summary>The 3D Renderer's material scene (wrap modes and occlusion textures) on a 240 by 120 target: see <see cref="MaterialScene"/>.</summary>
    public static readonly MaterialScene PbrMaterials = new();

    /// <summary>The same scene with the sun's shadow.</summary>
    public static readonly PbrScene PbrShadow = new("pbr-shadow", shadows: true);

    /// <summary>The 3D Renderer's ten thousand instances of three meshes, batched by the renderer, on a 400 by 400 target: see <see cref="InstancingScene"/>.</summary>
    public static readonly InstancingScene Instancing = new();

    /// <summary>The scene with no shadow and its camera's exposure raised by one stop (ADR 0039).</summary>
    public static readonly PbrScene PbrExposed = new("pbr-exposure", shadows: false, exposureStops: 1);

    /// <summary>The 3D Renderer's skinned and morphed ribbons seen from the front, on a 160 by 120 target: see <see cref="SkinnedScene"/>.</summary>
    public static readonly SkinnedScene Skinned = new("skinned", shadows: false);

    /// <summary>The bent ribbon laid flat in the sun, with its shadow.</summary>
    public static readonly SkinnedScene SkinnedShadow = new("skinned-shadow", shadows: true);

    /// <summary>A skinned and animated glTF model imported, loaded and posed the way a Game does it, drawn three times at three times of its clip: see <see cref="SkinnedGltfScene"/>.</summary>
    public static readonly SkinnedGltfScene SkinnedGltf = new();

    /// <summary>The 3D Renderer's wall of two opaque and two cut-out cells in a low sun, with the alpha-masked shadow of the opaque cells, on a 160 by 120 target: see <see cref="MaskedShadowScene"/>.</summary>
    public static readonly MaskedShadowScene MaskedShadow = new("masked-shadow", masked: true);

    /// <summary>The same wall with its material in opaque mode, whose shadow is the whole wall's: a control for the Cases, with no golden.</summary>
    public static readonly MaskedShadowScene MaskedShadowOpaque = new("masked-shadow-opaque", masked: false);

    /// <summary>Three identical instances of the masked wall, which the renderer batches into one instanced draw in the lit pass and in the shadow pass (ADR 0037): a control for the Cases, with no golden.</summary>
    public static readonly MaskedShadowScene MaskedShadowInstances = new("masked-shadow-instances", masked: true, copies: 3);

    /// <summary>A quad drawn as it is and mirrored about its middle, the winding-reversing transform of the 3D Renderer: a control for the Cases, with no golden: see <see cref="MirroredScene"/>.</summary>
    public static readonly MirroredScene Mirrored = new();

    private const string BitmapText = "Hamburgefonts: quick brown fox jumps over the lazy dog";

    /// <summary>Lato text at its exact pixel size from a bitmap atlas, wrapped over several lines, with a coloured span and a larger one (ADR 0015).</summary>
    public static readonly TextScene TextBitmap = new(
        "text-bitmap", AtlasMode.Bitmap, 200, 112, new Rgba(20, 24, 36, 255), BitmapText, TextStyle.Plain(SceneFonts.Lato, 20), 188,
        [Span(BitmapText, "quick brown", 0xFFC040FF, 0), Span(BitmapText, "fox", 0x80E0FFFF, 28)], 6, 4);

    private const string MtsdfText = "Scalable text: sharp at any size";

    /// <summary>Lato text from an MTSDF atlas drawn at three sizes from one field size (ADR 0015).</summary>
    public static readonly TextScene TextMtsdf = new(
        "text-mtsdf", AtlasMode.Mtsdf, 256, 144, new Rgba(20, 24, 36, 255), MtsdfText, TextStyle.Plain(SceneFonts.Lato, 30) with { Mode = AtlasMode.Mtsdf }, 244,
        [Span(MtsdfText, "sharp", 0xFFC040FF, 44), Span(MtsdfText, "any size", 0x80E0FFFF, 18)], 6, 4);

    /// <summary>The 2D Renderer's lit scene on a 64 by 64 target: see <see cref="LitScene"/>.</summary>
    public static readonly LitScene Lit = new();

    /// <summary>The retained GUI on a 160 by 96 target: see <see cref="GuiScene"/>.</summary>
    public static readonly GuiScene Gui = new();

    /// <summary>The sample game Crate Dash, played by the bot of its Recording and drawn offline, on a 440 by 280 target: see <see cref="CrateDashScene"/>.</summary>
    public static readonly CrateDashScene CrateDash = new();

    /// <summary>The 2D stress demo, played on the Cases' small ladder and drawn offline, on a 640 by 360 target: see <see cref="Stress2DScene"/>.</summary>
    public static readonly Stress2DScene Stress2D = new();

    /// <summary>The Debug UI's three panels on a 568 by 304 target: see <see cref="DebugUiScene"/>.</summary>
    public static readonly DebugUiScene DebugUi = new();

    /// <summary>Four hand-built BC blocks (BC1, BC3, BC5 and BC7) sampled as four cells on a 64 by 16 target: see <see cref="BlockTextureScene"/>.</summary>
    public static readonly BlockTextureScene BlockTextures = new();

    /// <summary>The 3D stress sample at Frame 120 of its scripted session (level 3 of 8: 2000 instances, 32 characters), on a 480 by 300 target: see <see cref="Stress3DScene"/>.</summary>
    public static readonly Stress3DScene Stress3DEarly = new("stress-3d-early", 120, "stress 3d early");

    /// <summary>The same at Frame 190 (level 4 of 8: 4000 instances, 64 characters).</summary>
    public static readonly Stress3DScene Stress3DLate = new("stress-3d-late", 190, "stress 3d late");

    /// <summary>Every scene that has a golden.</summary>
    public static readonly Scene[] All = [Triangle, ColoredTriangle, BlockTextures, TextBitmap, TextMtsdf, Sprites, Gui, DebugUi, Pbr, PbrShadow, PbrExposed, PbrMaterials, Instancing, Skinned, SkinnedShadow, SkinnedGltf, MaskedShadow, TilemapScene.Orthogonal, TilemapScene.Isometric, TilemapScene.Hexagonal, Lit, CrateDash, Stress2D, Stress3DEarly, Stress3DLate];

    private static TextSpan Span(string text, string part, uint color, float size) => new(text.IndexOf(part, StringComparison.Ordinal), part.Length, color, size, 400, 0);
}

using System.IO;
using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Ecs;
using DotNetGE.Graphics;
using DotNetGE.Gui;
using DotNetGE.Gui.Layout;
using DotNetGE.Gui.Renderer;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;
using TextureUsage = DotNetGE.Rhi.TextureUsage;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The retained GUI's picture (ADR 0012, ADR 0020): a small tree of nodes laid out by the real layout pass, turned into draw commands and drawn by the <see cref="GuiRenderer"/> through the RHI on
/// the Vulkan Backend, with the GUI shader compiled by our own Shader Compiler, into a 160 by 96 target (no scaling: a logical unit is a pixel).
/// </summary>
/// <remarks>
/// Every edge falls on a whole pixel, so the picture is the same on every rasterizer. The root is a column with 8 units of padding and 8 between its rows, so its three rows are:
/// <list type="bullet">
/// <item><description>y 8 to 32: three buttons 44 wide, 6 apart, at x 8, 58 and 108. The first is idle, the second hovered and the third focused (a 2 unit border); each carries a word of Lato.</description></item>
/// <item><description>y 40 to 56: a progress bar at one half, so its fill covers x 8 to 80 and its track x 80 to 152.</description></item>
/// <item><description>y 64 to 88: a scroll area at x 8 to 108 whose three items are 16 high (y 64 to 80, 80 to 96, 96 to 112) and so the second is cut at the area's bottom, y 88, and the third is not drawn;
/// and the split image (red left half, green right) at x 116 to 152.</description></item>
/// </list>
/// </remarks>
internal sealed class GuiScene : Scene
{
    /// <summary>The colours the Theme gives, as 8-bit channels (the target is not sRGB, so what the shader writes is what is read back).</summary>
    public static readonly Rgba Panel = new(24, 28, 44, 255);
    public static readonly Rgba Idle = new(70, 90, 170, 255);
    public static readonly Rgba Hover = new(100, 130, 220, 255);
    public static readonly Rgba Edge = new(255, 200, 64, 255);
    public static readonly Rgba Ink = new(240, 240, 240, 255);
    public static readonly Rgba Track = new(50, 50, 60, 255);
    public static readonly Rgba Fill = new(64, 224, 128, 255);
    public static readonly Rgba Well = new(10, 10, 16, 255);
    public static readonly Rgba Thumb = new(200, 200, 210, 255);
    public static readonly Rgba Gold = new(230, 180, 30, 255);
    public static readonly Rgba Teal = new(30, 180, 230, 255);
    public static readonly Rgba Red = new(255, 0, 0, 255);
    public static readonly Rgba Green = new(0, 255, 0, 255);

    private const ulong GoldStyle = 30;
    private const ulong TealStyle = 31;

    public GuiScene()
        : base("gui", "(the GUI shader)", 160, 96, new Rgba(0, 0, 0, 255))
    {
    }

    private static Vector4 Of(Rgba color) => new(color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f);

    private static GuiVisual Look(Rgba background, Rgba border, float borderWidth, Rgba foreground, Rgba accent) =>
        new(Of(background), Of(border), borderWidth, Of(foreground), Of(accent));

    /// <summary>A Theme of literal colours: each role has its own Style, and two more are there for a node to name.</summary>
    private static GuiThemeSet Themes()
    {
        GuiStyle Plain(ulong id, Rgba background) => new(id, Look(background, background, 0f, Ink, Fill)) { FontSize = 12f, Padding = 4f };

        var panel = Plain(10, Panel);
        var button = new GuiStyle(11, Look(Idle, Idle, 0f, Ink, Fill))
        {
            Hovered = Look(Hover, Hover, 0f, Ink, Fill),
            Pressed = Look(Hover, Hover, 0f, Ink, Fill),
            Focused = Look(Idle, Edge, 2f, Ink, Fill),
            Disabled = Look(Idle, Idle, 0f, Ink, Fill),
            FontSize = 12f,
            Padding = 4f,
        };
        var progress = new GuiStyle(12, Look(Track, Track, 0f, Ink, Fill)) { FontSize = 12f, Padding = 4f };
        var scroll = new GuiStyle(13, Look(Well, Well, 0f, Ink, Thumb)) { FontSize = 12f, Padding = 4f };
        var theme = new GuiTheme(0, panel).Add(button).Add(progress).Add(scroll).Add(Plain(GoldStyle, Gold)).Add(Plain(TealStyle, Teal));
        theme.SetDefault(GuiRole.Button, button).SetDefault(GuiRole.ProgressBar, progress).SetDefault(GuiRole.ScrollArea, scroll);
        return new GuiThemeSet { Default = theme };
    }

    private static LayoutStyle Box(float width, float height, FlexDirection direction = FlexDirection.Row)
    {
        var style = LayoutStyle.Default;
        style.Width = Length.Px(width);
        style.Height = Length.Px(height);
        style.FlexDirection = direction;
        style.FlexShrink = 0f;
        return style;
    }

    /// <inheritdoc />
    public override byte[] Render(ImageContext context)
    {
        var device = context.Device;
        var assets = SpriteScene.LoadAtlas(device);
        var fonts = new GuiFonts();
        fonts.Add(0, File.ReadAllBytes(Path.Combine(OracleCache.Require("font-lato-regular"), "Lato-Regular.ttf")));

        using var world = new World();
        Build(world);
        GuiLayoutPass.Compute(world, Width, Height);
        var commands = new System.Collections.Generic.List<GuiDrawCommand>();
        GuiDrawList.Build(world, Themes(), 1f, commands);

        var shader = new ShaderModuleDescriptor(ShaderFormat.SpirV, Shaders.SpirvOf("gui", GuiShader.Wgsl), "gui");
        using var renderer = new GuiRenderer(device, shader, TextureFormat.Rgba8Unorm, fonts, 1 << 22);
        var target = device.CreateTexture(new TextureDescriptor((uint)Width, (uint)Height, TextureFormat.Rgba8Unorm, TextureUsage.RenderAttachment | TextureUsage.CopySrc, Label: "gui scene"));

        var encoder = device.CreateCommandEncoder("gui scene");
        var stats = renderer.Record(encoder, new GuiRenderTarget(target, (uint)Width, (uint)Height), commands.ToArray(), world, assets, new Color(0, 0, 0, 1));
        encoder.Finish();
        device.Queue.Submit(encoder);
        Assert.True(stats.MissingGlyphs == 0, $"{Name}: the renderer drew {stats} but should have every glyph in its first frame");
        return ReadBack(device, target);
    }

    private static void Build(World world)
    {
        var rootStyle = Box(160f, 96f, FlexDirection.Column);
        rootStyle.Padding.SetAll(Length.Px(8f));
        rootStyle.RowGap = Length.Px(8f);
        var root = GuiNodes.CreateRoot(world, 160f, 96f, rootStyle);

        var buttons = GuiNodes.Create(world, root, GuiRole.Container, WithGap(Box(144f, 24f), 6f));
        var idle = Labelled(world, buttons, GuiRole.Button, 44f, 24f, "Idle");
        var hover = Labelled(world, buttons, GuiRole.Button, 44f, 24f, "Hover");
        var focus = Labelled(world, buttons, GuiRole.Button, 44f, 24f, "Focus");
        world.Get<GuiState>(idle).Flags = GuiStateFlags.None;
        world.Get<GuiState>(hover).Flags = GuiStateFlags.Hovered;
        world.Get<GuiState>(focus).Flags = GuiStateFlags.Focused;

        var progress = GuiNodes.Create(world, root, GuiRole.ProgressBar, Box(144f, 16f));
        world.Get<GuiValue>(progress) = new GuiValue { Value = 0.5f, Min = 0f, Max = 1f };

        var row = GuiNodes.Create(world, root, GuiRole.Container, WithGap(Box(144f, 24f), 8f));
        var area = GuiNodes.Create(world, row, GuiRole.ScrollArea, Box(100f, 24f, FlexDirection.Column));
        var first = GuiNodes.Create(world, area, GuiRole.Container, Box(100f, 16f));
        var second = GuiNodes.Create(world, area, GuiRole.Container, Box(100f, 16f));
        GuiNodes.Create(world, area, GuiRole.Container, Box(100f, 16f));
        world.Get<GuiLook>(first).Style = GoldStyle;
        world.Get<GuiLook>(second).Style = TealStyle;

        var picture = GuiNodes.Create(world, row, GuiRole.Image, Box(36f, 24f));
        world.Add(picture, new GuiImage { Image = AssetId.FromPath(DotNetGE.Graphics.Cases.BakedSprites.AtlasPath, "sprites/split"), Tint = Vector4.One });
    }

    private static LayoutStyle WithGap(LayoutStyle style, float gap)
    {
        style.ColumnGap = Length.Px(gap);
        return style;
    }

    private static Entity Labelled(World world, Entity parent, GuiRole role, float width, float height, string text)
    {
        var node = GuiNodes.Create(world, parent, role, Box(width, height));
        world.Add(node, new GuiText { Text = world.Text.Create(text) });
        return node;
    }
}

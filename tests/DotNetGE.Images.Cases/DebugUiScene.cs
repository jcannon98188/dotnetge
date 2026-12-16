using System;
using System.Collections.Generic;
using System.IO;
using DotNetGE.DebugUi;
using DotNetGE.Ecs;
using DotNetGE.Graphics;
using DotNetGE.Gui;
using DotNetGE.Gui.Renderer;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;
using TextureUsage = DotNetGE.Rhi.TextureUsage;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The Debug UI's picture (ADR 0012, ADR 0020): the three panels the engine ships, drawn by the <see cref="GuiRenderer"/> through the RHI on the Vulkan Backend into a 568 by 304 target (no scaling: a
/// logical unit is a pixel), over a World of two Entities, one of them selected in the Entity browser, and eight recorded Frame times.
/// </summary>
/// <remarks>
/// The windows sit where the service puts them (see <c>AddDefaultPanels</c>), every edge on a whole pixel, so the picture is the same on every rasterizer:
/// <list type="bullet">
/// <item><description>Frame time: x 8 to 228, y 8 to 144. Its title bar is y 8 to 28, then padding to 34 and four 16 high rows of text to 98, then the graph of eight bars 26 wide, y 98 to 138.</description></item>
/// <item><description>World: x 8 to 228, y 152 to 296, two archetypes of two lines each.</description></item>
/// <item><description>Entities: x 236 to 556, y 8 to 264; the Entity at the top of the list is selected, so its button is highlighted and its Components follow the list.</description></item>
/// </list>
/// </remarks>
internal sealed class DebugUiScene : Scene
{
    /// <summary>
    /// The colours the Debug UI draws with, worked out by hand as 8-bit channels (the target is not sRGB, so what the shader writes is what is read back). A window is (0.06, 0.07, 0.09) at alpha 0.88 over
    /// black: (13, 16, 20). Its title bar is (0.17, 0.22, 0.32) at 0.96 over that window: (42, 54, 79). A graph's back is black at 0.5 over the window: (7, 8, 10). A bar is (0.35, 0.85, 0.45) opaque:
    /// (89, 217, 115). A button is (0.22, 0.24, 0.3) opaque: (56, 61, 77), and a highlighted one (0.25, 0.45, 0.75): (64, 115, 191).
    /// </summary>
    public static readonly Rgba Window = new(13, 16, 20, 255);
    public static readonly Rgba TitleBar = new(42, 54, 79, 255);
    public static readonly Rgba GraphBack = new(7, 8, 10, 255);
    public static readonly Rgba Bar = new(89, 217, 115, 255);
    public static readonly Rgba Button = new(56, 61, 77, 255);
    public static readonly Rgba Highlight = new(64, 115, 191, 255);
    public static readonly Rgba Black = new(0, 0, 0, 255);

    /// <summary>The Frame times recorded, in milliseconds: the fourth Frame took twice as long as most. Eight bars make each 26 wide in the graph's 208, a whole number of pixels.</summary>
    public static readonly double[] FrameTimes = [16.0, 17.0, 16.0, 33.0, 16.0, 20.0, 18.0, 16.0];

    public DebugUiScene()
        : base("debugui", "(the GUI shader)", 568, 304, new Rgba(0, 0, 0, 255))
    {
    }

    /// <inheritdoc />
    public override byte[] Render(ImageContext context)
    {
        var device = context.Device;
        var assets = SpriteScene.LoadAtlas(device);
        var fonts = new GuiFonts();
        fonts.Add(0, File.ReadAllBytes(Path.Combine(OracleCache.Require("font-lato-regular"), "Lato-Regular.ttf")));

        using var world = new World();
        var inspected = world.Create();
        world.Add(inspected, new GuiText { Text = world.Text.Create("Health"), Size = 12f });
        world.Add(inspected, new GuiValue { Value = 0.75f, Min = 0f, Max = 1f });
        var other = world.Create();
        world.Add(other, new GuiValue { Value = 3f, Min = 0f, Max = 10f });

        var ui = new DebugUiService { Font = 0, Visible = true };
        ui.AddDefaultPanels();
        foreach (var milliseconds in FrameTimes)
        {
            ui.Record(TimeSpan.FromMilliseconds(milliseconds));
        }

        ui.SelectedEntity = inspected;
        var commands = new List<GuiDrawCommand>();
        ui.Append(world, 1f, commands);

        var shader = new ShaderModuleDescriptor(ShaderFormat.SpirV, Shaders.SpirvOf("gui", GuiShader.Wgsl), "gui");
        using var renderer = new GuiRenderer(device, shader, TextureFormat.Rgba8Unorm, fonts, 1 << 22);
        var target = device.CreateTexture(new TextureDescriptor((uint)Width, (uint)Height, TextureFormat.Rgba8Unorm, TextureUsage.RenderAttachment | TextureUsage.CopySrc, Label: "debug ui scene"));

        var encoder = device.CreateCommandEncoder("debug ui scene");
        var stats = renderer.Record(encoder, new GuiRenderTarget(target, (uint)Width, (uint)Height), commands.ToArray(), world, assets, new Color(0, 0, 0, 1));
        encoder.Finish();
        device.Queue.Submit(encoder);
        Assert.True(stats.MissingGlyphs == 0, $"{Name}: the renderer drew {stats} but should have every glyph in its first frame");
        return ReadBack(device, target);
    }
}

using System;
using System.IO;
using System.Linq;
using CrateDash;
using CrateDash.Cases;
using CrateDash.Presentation;
using DotNetGE.Content.Cases;
using DotNetGE.Graphics;
using DotNetGE.Hosting;
using DotNetGE.Recordings;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// What a Launcher does for Crate Dash (ADR 0008, ADR 0029; engine-v1-build/59), over an offscreen Graphics Service and the headless layer instead of a window: the <see cref="CrateDashScreen"/> given to the host as
/// its extra Systems, the Service in the Game's Services, and the bot's session played through the Game's own Frames. The Game draws a picture every Frame it has a backbuffer for, the sparks are in it once the bot
/// has collected a crate, and (with no font, so no label to add to the restart button) the Game's World, which a Recording hashes, is the same as the one of a Game that has no screen.
/// </summary>
public static class CrateDashScreenCases
{
    private const int Frames = 120;

    [Case(ImageCapabilities.Vulkan)]
    public static void Vulkan_the_Game_draws_a_picture_with_sparks_every_Frame() => Draws(ImageBackendKind.Vulkan);

    [Case(ImageCapabilities.D3D12)]
    public static void D3D12_the_Game_draws_a_picture_with_sparks_every_Frame() => Draws(ImageBackendKind.D3D12);

    [Case(ImageCapabilities.Vulkan)]
    public static void Vulkan_a_screen_without_a_font_leaves_the_Games_World_as_a_Game_without_a_screen_has_it() => LeavesTheWorld(ImageBackendKind.Vulkan);

    [Case(ImageCapabilities.D3D12)]
    public static void D3D12_a_screen_without_a_font_leaves_the_Games_World_as_a_Game_without_a_screen_has_it() => LeavesTheWorld(ImageBackendKind.D3D12);

    private static void Draws(ImageBackendKind kind)
    {
        using var context = ImageContext.Open(kind);
        var font = File.ReadAllBytes(Path.Combine(OracleCache.Require("font-lato-regular"), "Lato-Regular.ttf"));
        var played = Play(context, font);

        Assert.True(played.Frames >= Frames, "the Game ran its Frames: " + played.Frames);
        Assert.Equal(played.Frames, played.FramesDrawn);
        Assert.True(played.MostSprites > 20, "the picture has the arena's sprites in it: " + played.MostSprites);
        Assert.True(played.MostGuiCommands > 0, "the HUD is in the picture: " + played.MostGuiCommands);
        Assert.Equal(0, played.MissingGlyphs);
        Assert.True(played.Bursts >= 1, "the bot collected a crate in " + Frames + " Frames: " + played.Bursts);
        Assert.True(played.MostSparkDraws > 0, "the sparks of the collected crate were drawn: " + played.MostSparkDraws);
        Assert.True(played.SparkFramesDrawn > 0 && played.SparkFramesDrawn < played.FramesDrawn, "the Screen counts the Frames the sparks were drawn in, a few of the Frames it drew: " + played.SparkFramesDrawn);
        Assert.True(played.Diagnostics.Count == 0, "the Device reported: " + string.Join(" | ", played.Diagnostics));
    }

    private static void LeavesTheWorld(ImageBackendKind kind)
    {
        ulong bare;
        using (var plain = new Rig())
        {
            Session.Run(plain.Host, plain.Layer, plain.Frame, Frames);
            bare = WorldHash.Of(plain.Game);
        }

        using var context = ImageContext.Open(kind);
        var played = Play(context, font: null);
        Assert.Equal(bare, played.WorldHash);
    }

    private static Played Play(ImageContext context, ReadOnlyMemory<byte>? font)
    {
        using var graphics = new GraphicsService(context.Device, new GraphicsOptions { OffscreenBackbuffer = true, OffscreenFormat = TextureFormat.Rgba8UnormSrgb, PresentToSurface = false });
        using var screen = new CrateDashScreen(graphics, font);
        using var rig = new Rig(options => options.ExtraSystems = screen.Systems);
        screen.Attach(rig.Host);
        rig.Game.Services.Add(graphics);

        var played = new Played();
        Session.Run(rig.Host, rig.Layer, operation =>
        {
            rig.Frame(operation);
            var drew = screen.LastDraw;
            played.MostSprites = Math.Max(played.MostSprites, drew.Sprites);
            played.MostSparkDraws = Math.Max(played.MostSparkDraws, drew.ParticleDraws);
            played.MostGuiCommands = Math.Max(played.MostGuiCommands, drew.GuiCommands);
            played.MissingGlyphs += drew.MissingGlyphs;
        }, Frames);

        played.Frames = rig.Game.Services.Get<TimeService>().FrameCount;
        played.FramesDrawn = screen.FramesDrawn;
        played.Bursts = screen.Effects.BurstsSetOff;
        played.SparkFramesDrawn = screen.SparkFramesDrawn;
        played.WorldHash = WorldHash.Of(rig.Game);
        played.Diagnostics = context.Device.TakeDiagnostics().Select(d => d.ToString() ?? string.Empty).ToArray();
        return played;
    }

    private sealed class Played
    {
        public long Frames { get; set; }

        public long FramesDrawn { get; set; }

        public int MostSprites { get; set; }

        public int MostSparkDraws { get; set; }

        public int MostGuiCommands { get; set; }

        public int MissingGlyphs { get; set; }

        public int Bursts { get; set; }

        public long SparkFramesDrawn { get; set; }

        public ulong WorldHash { get; set; }

        public System.Collections.Generic.IReadOnlyList<string> Diagnostics { get; set; } = [];
    }
}

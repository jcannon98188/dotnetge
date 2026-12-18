using System;
using System.Linq;
using Stress3D;
using Stress3D.Presentation;
using DotNetGE.Content.Build;
using DotNetGE.Graphics;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The 3D stress sample's picture (ADR 0044, showcase-demos/14), drawn offline through the RHI and read back: two fixed Frames of the scripted session against goldens the Vulkan reference Backend made (the
/// Direct3D 12 Backend's pictures of the same Frames against the same goldens, in <see cref="D3D12SceneCases"/>' manner), and the things a frame is about against values worked out from the Game's own state
/// and from the geometry of <see cref="StressPresenter"/>: the sky the camera clears to, the counter's bar and its colours, what the Renderer was given and how few draw calls it made of it.
/// </summary>
public static class Stress3DCases
{
    /// <summary>How many instances batching takes to one lit draw, at the least, over a whole frame of this scene (it measured about 14 at the third level).</summary>
    private const int LitInstancesPerDraw = 4;

    /// <summary>The same for the shadow pass.</summary>
    private const int ShadowInstancesPerDraw = 4;

    [Case(ImageCapabilities.Vulkan)]
    public static void The_stress_frame_at_the_third_level_matches_its_golden() => Matches(Scenes.Stress3DEarly, ImageBackendKind.Vulkan, string.Empty);

    [Case(ImageCapabilities.Vulkan)]
    public static void The_stress_frame_at_the_fourth_level_matches_its_golden() => Matches(Scenes.Stress3DLate, ImageBackendKind.Vulkan, string.Empty);

    [Case(ImageCapabilities.D3D12)]
    public static void The_stress_frame_at_the_third_level_matches_the_Vulkan_golden_on_Direct3D_12() => Matches(Scenes.Stress3DEarly, ImageBackendKind.D3D12, "d3d12-");

    [Case(ImageCapabilities.D3D12)]
    public static void The_stress_frame_at_the_fourth_level_matches_the_Vulkan_golden_on_Direct3D_12() => Matches(Scenes.Stress3DLate, ImageBackendKind.D3D12, "d3d12-");

    /// <summary>The scene is the scripted session where the script puts it: the third level of the script's four is the one that has 2000 instances and 32 characters, the fourth 4000 and 64.</summary>
    [Case]
    public static void The_two_frames_are_the_session_at_levels_two_and_three()
    {
        using var early = Scenes.Stress3DEarly.Play();
        using var late = Scenes.Stress3DLate.Play();

        Assert.Equal(2, early.World.GetResource<Stage>().Level);
        Assert.Equal(3, late.World.GetResource<Stage>().Level);
        Assert.Equal(2000, Levels.Instances(2));
        Assert.Equal(4000, Levels.Instances(3));
        Assert.Equal(Levels.Props(2), early.World.GetResource<Stage>().PropsBuilt);
        Assert.Equal(Levels.Characters(3), late.World.GetResource<Stage>().WalkersBuilt);
    }

    /// <summary>
    /// The camera clears to the sky and the counter's bar is drawn over the picture: the top right corner, which looks above the arena's far edge, is the sky stored as sRGB; the bar's fill is the budget's colour
    /// (green while it is kept) from the panel's left edge for twelve of the budget's thirty-three milliseconds of bar, and the rest of the bar is the track's colour. The bar's place is worked out from the
    /// counter's layout at a scale of two pixels to a font pixel: the panel's text starts 12 pixels in, its bar is the ninth row of 16 pixels below the panel's top at 8, so rows 140 to 147, 224 pixels long
    /// for two budgets of 16.67 ms and so 80 pixels filled for 12 ms.
    /// </summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void The_sky_and_the_counters_bar_are_where_the_layout_puts_them()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.Stress3DEarly;
        var pixels = scene.Render(context);
        var tolerance = ImageTolerances.Load()["stress-3d-probe"];

        Probe.Near(pixels, scene, 470, 3, Stress3DScene.SkyStored, tolerance, "the sky above the arena's far edge, top right");
        var good = new Rgba(ToneMapOracle.Srgb(0.18), ToneMapOracle.Srgb(0.85), ToneMapOracle.Srgb(0.35), 255);
        Probe.NearRgb(pixels, scene, 52, 144, good, tolerance, "the bar's fill, 40 pixels into the 80 pixels that 12 ms fills");
        Probe.NearRgb(pixels, scene, 88, 144, good, tolerance, "the bar's fill, just inside its 80 pixels");
        var track = new Rgba(ToneMapOracle.Srgb(0.15), ToneMapOracle.Srgb(0.16), ToneMapOracle.Srgb(0.20), 255);
        Probe.NearRgb(pixels, scene, 150, 144, track, tolerance, "the bar's track beyond the fill");

        // The panel is a translucent dark square (linear 0.02, 0.03, 0.05 at an alpha of 0.62) under the text; at (40, 130) the camera sees sky through it, so the texel is the two blended in linear light.
        var blended = new Rgba(
            ToneMapOracle.Srgb((0.38 * StressPresenter.Sky.X) + (0.62 * 0.02)),
            ToneMapOracle.Srgb((0.38 * StressPresenter.Sky.Y) + (0.62 * 0.03)),
            ToneMapOracle.Srgb((0.38 * StressPresenter.Sky.Z) + (0.62 * 0.05)),
            255);
        Probe.NearRgb(pixels, scene, 40, 130, blended, tolerance, "the sky seen through the counter's translucent panel, below its bar");
    }

    /// <summary>What the Renderer was given is what the World holds, and it made few draw calls of it: that batching is what lets the scene scale (ADR 0037).</summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void The_Renderer_is_given_every_instance_of_the_World_in_a_few_draw_calls()
    {
        using var context = ImageContext.Open();
        foreach (var scene in new[] { Scenes.Stress3DEarly, Scenes.Stress3DLate })
        {
            using var rig = scene.Play();
            scene.Render(context, rig);
            var stats = scene.LastStats;
            var level = rig.World.GetResource<Stage>().Level;

            Assert.Equal(1 + Levels.Instances(level), stats.Instances);
            Assert.Equal(Levels.Characters(level), stats.Characters);
            Assert.True(stats.Meshes.Instances <= stats.Instances && stats.Meshes.Instances > stats.Instances * 3 / 4, $"{scene.Name}: {stats.Meshes.Instances} of {stats.Instances} instances reached the lit pass; the camera sees most of the arena, so culling takes only the few behind it");

            // A deformed mesh is a draw of its own (ADR 0037), so each character costs one lit draw; the props are batched by mesh, but the frustum culls some of them and a culled instance ends a run, so the
            // draws of the props are the kinds of prop and material plus the gaps the culling leaves among them. Batching has to take at least four instances to a draw, over the whole frame, or it is not working.
            Assert.True(stats.Meshes.Draws >= stats.Characters, $"{scene.Name}: {stats.Meshes.Draws} lit draws for {stats.Characters} characters, each of which is a draw of its own");
            Assert.True(stats.Meshes.Draws * LitInstancesPerDraw <= stats.Meshes.Instances, $"{scene.Name}: {stats.Meshes.Draws} lit draw calls for {stats.Meshes.Instances} instances; batching should take {LitInstancesPerDraw} instances to a draw at least");
            Assert.True(stats.Meshes.ShadowDraws > 0 && stats.Meshes.ShadowDraws * ShadowInstancesPerDraw <= stats.Meshes.ShadowInstances, $"{scene.Name}: {stats.Meshes.ShadowDraws} shadow draw calls for {stats.Meshes.ShadowInstances} casters; batching should take {ShadowInstancesPerDraw} casters to a draw at least");

            // The counter: the panel, the 75 glyphs of its seven lines of text (9, 13, 12, 7, 11, 11 and 12; a space has no sprite), twelve boxes for the level, and the bar's track, fill and mark.
            Assert.Equal(1 + 75 + 12 + 3, stats.Sprites);
        }
    }

    /// <summary>The two Frames are different pictures: a Presenter that drew a fixed scene (or ignored the World) would give the same one twice.</summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void The_picture_follows_the_Game_from_one_level_to_the_next()
    {
        using var context = ImageContext.Open();
        var early = Scenes.Stress3DEarly.Render(context);
        var late = Scenes.Stress3DLate.Render(context);

        var diff = ImageDiff.Compare(Stress3DScene.TargetWidth, Stress3DScene.TargetHeight, early, late, 8);

        Assert.True(diff.Fraction > 0.10, $"the two Frames differ in {diff.Fraction:P1} of their texels; a level more of props and characters, and the camera's turn, should change far more");
    }

    /// <summary>Drawing the same Frame twice gives the same picture: the Presenter keeps state (its candidates, its poses), and none of it may leak from one picture into the next.</summary>
    [Case(ImageCapabilities.Vulkan)]
    public static void The_same_Frame_drawn_twice_is_the_same_picture()
    {
        using var context = ImageContext.Open();
        var scene = Scenes.Stress3DEarly;
        var first = scene.Render(context);
        var second = scene.Render(context);

        var diff = ImageDiff.Compare(scene.Width, scene.Height, first, second, 0);

        Assert.Equal(0, diff.Differing);
    }

    /// <summary>
    /// The world's art is baked under BC the way a Game's build bakes it: its four textures come out as BC7 blocks with the whole mip chain, a quarter of the bytes of RGBA8, and the counter's atlas, whose pixel
    /// glyphs a block would smear across their neighbours, as plain RGBA8.
    /// </summary>
    [Case]
    public static void The_world_bakes_its_textures_as_BC7_and_the_counters_font_as_RGBA8()
    {
        var bc = StressContent.BakeWorld(TextureCompression.BC);
        var plain = StressContent.BakeWorld(TextureCompression.None);

        var bcBytes = bc.Files.Values.Sum(f => (long)f.Length);
        var plainBytes = plain.Files.Values.Sum(f => (long)f.Length);

        // Four 64 by 64 textures with a mip chain down to one texel: 4 bytes a texel as RGBA8, one a texel as BC7 (a block of 16 bytes holds 16 texels), and the chain is a third as long again.
        var chain = (64 * 64) + (32 * 32) + (16 * 16) + (8 * 8) + (4 * 4) + 4 + 4 + 4;
        Assert.True(plainBytes - bcBytes >= 4 * chain * 2, $"BC saves {plainBytes - bcBytes} bytes of {plainBytes}; four textures of {chain} texels each should save at least {4 * chain * 2}");
    }

    /// <summary>
    /// The Presenter's own work in a Frame allocates nothing in steady state, at the first, the fourth and the last level, with the counter drawn and not (showcase-demos/14): the gather of up to 32,000
    /// candidates, the eight shared poses of the crowd and the counter's text, boxes and bars are written into arrays made once. The Game is stepped between Frames so the camera, the crowd and the poses move.
    /// Steady state is reached when 60 Frames in a row allocate nothing (the runtime's tiered compiler allocates for a while after a method first runs, so a count of warm-up Frames would be a guess); a Presenter
    /// that allocated every Frame, as the animation's clip binding did before it was fixed (a delegate for each Evaluate of each pose), never reaches it. The Renderers' recording and the Backends' encoders are
    /// the engine's own cost and are not in this figure; the sample's bench reports them on the real Backends.
    /// </summary>
    [Case]
    public static void The_Presenter_allocates_nothing_of_its_own_in_a_warm_Frame_at_any_level()
    {
        foreach (var level in new[] { 0, 3, Levels.Highest })
        {
            foreach (var counter in new[] { false, true })
            {
                var device = DeviceFactory.Create(new DotNetGE.Rhi.Null.NullBackend());
                using var rig = new Stress3D.Cases.Rig();
                rig.Host.RequestLevel(level);
                rig.Step(4);
                Assert.Equal(level, rig.World.GetResource<Stage>().Level);

                var last = Scenes.Stress3DEarly.UntilItAllocatesNothing(device, rig, counter);

                Assert.Equal(0L, last, $"bytes the last allocating Frame took at level {level} with the counter {(counter ? "drawn" : "off")}, when 20,000 Frames never gave 60 in a row that allocated nothing");
            }
        }
    }

    private static void Matches(Stress3DScene scene, ImageBackendKind kind, string prefix)
    {
        using var context = ImageContext.Open(kind);
        var pixels = scene.Render(context);

        Goldens.AssertMatches(scene, pixels, context, ImageTolerances.Load(), prefix);
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Ecs;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Assets;
using DotNetGE.Particles;
using DotNetGE.Tools.DevLauncher;
using DotNetGE.Transforms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Tests.DevLauncher;

/// <summary>
/// What the launcher puts on screen beyond the GUI (showcase-demos/02, carry-over from engine-v1-build/56): a Particle Emitter in the Game's World is drawn into the window by the Particle Renderer, the Debug UI is
/// drawn over the Game by the GUI Renderer, and the 2D Renderer draws sprites of a baked atlas, whose picture is read back and compared with a golden within the named tolerances of <c>tolerances.json</c>
/// (ADR 0020). Each Backend the launcher has (Vulkan, Direct3D 12) runs every test; the browser Backend's launcher has its own lane (<c>DotNetGE.Launcher.Browser.Canvas</c>). A test the machine cannot run
/// is inconclusive, as in <see cref="EngineRenderingTests"/>.
/// </summary>
[TestClass]
public sealed class LauncherPixelsTests
{
    private const string AtlasPath = "sprites/hero.atlas";
    private const int PicturePixelsPerUnit = 4;

    [TestMethod]
    public void A_Particle_Emitter_of_the_Game_is_drawn_into_the_window_over_Vulkan() => AnEmitterIsDrawnIntoTheWindow(RenderBackendKind.Vulkan);

    [TestMethod]
    public void A_Particle_Emitter_of_the_Game_is_drawn_into_the_window_over_Direct3D_12() => AnEmitterIsDrawnIntoTheWindow(RenderBackendKind.D3D12);

    [TestMethod]
    public void The_Debug_UI_is_drawn_over_the_Game_in_the_window_over_Vulkan() => TheDebugUiIsDrawnIntoTheWindow(RenderBackendKind.Vulkan);

    [TestMethod]
    public void The_Debug_UI_is_drawn_over_the_Game_in_the_window_over_Direct3D_12() => TheDebugUiIsDrawnIntoTheWindow(RenderBackendKind.D3D12);

    [TestMethod]
    public void Sprites_of_a_baked_atlas_through_the_launcher_match_the_golden_over_Vulkan() => SpritesMatchTheGolden(RenderBackendKind.Vulkan);

    [TestMethod]
    public void Sprites_of_a_baked_atlas_through_the_launcher_match_the_golden_over_Direct3D_12() => SpritesMatchTheGolden(RenderBackendKind.D3D12);

    /// <summary>
    /// One Particle of size 2 sits at the origin for thirty seconds, in front of an orthographic camera that is 8 units tall and clears to blue: its quad is a quarter of the window's height on a side and
    /// centered, so the middle of the window is red and the corner stays blue. The Particles are drawn over what the camera cleared, which proves the order of the Render Systems.
    /// </summary>
    private static void AnEmitterIsDrawnIntoTheWindow(RenderBackendKind kind)
    {
        using var run = LauncherRun.OpenInWindow(kind);
        var definition = new EmitterDefinition
        {
            Name = "launcher probe",
            Duration = 1,
            Looping = true,
            Bursts = [new ParticleBurst(0, 1)],
            MaxParticles = 1,
            Lifetime = ParticleRange.Of(30),
            Speed = ParticleRange.Of(0),
            Size = ParticleRange.Of(2),
            StartColorA = new Vector4(1, 0, 0, 1),
            StartColorB = new Vector4(1, 0, 0, 1),
            Space = ParticleSpace.Local,
        };
        var handle = run.Rendering.Emitters.Register(definition);
        AddCamera(run.World);
        var emitter = run.World.Create();
        run.World.Add(emitter, Emitter.Create(handle, 1));
        run.World.Add(emitter, new WorldTransform { Matrix = Matrix4x4.Identity });

        run.Step(4);
        var picture = run.ReadBackbuffer("after the Emitter played");

        var middle = picture.At(picture.Width / 2, picture.Height / 2);
        Assert.IsTrue(middle.R > 200 && middle.G < 30 && middle.B < 30, $"the middle of the window is the Particle's red but is {middle}");
        var quarter = picture.Height / 8;
        var inside = picture.At((picture.Width / 2) + quarter - 3, (picture.Height / 2) - quarter + 3);
        Assert.IsTrue(inside.R > 200 && inside.G < 30, $"just inside the corner of the Particle's quad is red but is {inside}");
        var outside = picture.At((picture.Width / 2) + quarter + 3, (picture.Height / 2) - quarter - 3);
        Assert.IsTrue(outside.B > 200 && outside.R < 30, $"just outside the Particle's quad is the camera's blue but is {outside}");
        var corner = picture.At(4, 4);
        Assert.IsTrue(corner.B > 200 && corner.R < 30, $"the corner is the camera's blue but is {corner}");
        run.AssertNoDiagnostics();
    }

#pragma warning disable CS0162 // Unreachable code detected: the Debug UI is not compiled in a Release build.
    /// <summary>
    /// The Debug UI's window is a title bar over a body. Drawn over a black clear, the title bar is the dark blue of its title color and the body is nearly black but not black, because it is a translucent dark gray;
    /// outside the window the Service's black clear shows. The overlay starts hidden, so the test also sees that it draws nothing until it is shown.
    /// </summary>
    private static void TheDebugUiIsDrawnIntoTheWindow(RenderBackendKind kind)
    {
#if DOTNETGE_DEBUGUI
        using var run = LauncherRun.OpenInWindow(kind);
        var debugUi = run.Rendering.DebugUi;
        debugUi.AddPanel("probe", "Probe", frame => { }, x: 20, y: 20, width: 120);

        run.Step(3);
        var hidden = run.ReadBackbuffer("with the overlay hidden");
        Assert.AreEqual(default, debugUi.WindowBounds("probe"), "a hidden overlay draws no window");
        var spot = hidden.At(30, 30);
        Assert.AreEqual(0, spot.R + spot.G + spot.B, "nothing is drawn where the window will be");

        debugUi.Visible = true;
        run.Step(3);
        var shown = run.ReadBackbuffer("with the overlay shown");
        var bounds = debugUi.WindowBounds("probe");
        Assert.IsTrue(bounds.Width > 0 && bounds.Height > 0, "the overlay drew the window");
        var title = shown.At((int)bounds.X + 4, (int)bounds.Y + 4);
        Assert.IsTrue(title.B > 60 && title.B > title.R + 20, $"the title bar is the overlay's dark blue but is {title}");
        var body = shown.At((int)bounds.X + 4, (int)bounds.Y + (int)bounds.Height - 4);
        Assert.IsTrue(body.R + body.G + body.B > 0 && body.B < title.B, $"the body is the overlay's translucent dark gray but is {body}");
        var outside = shown.At(shown.Width - 8, shown.Height - 8);
        Assert.AreEqual(0, outside.R + outside.G + outside.B, "outside the window the Service's black clear shows");
        run.AssertNoDiagnostics();
#else
        // By design (ADR 0012): the Debug UI is a dev tool and a Release build does not contain it, so there is nothing to draw. The Merge Gate runs the Debug configuration, where this test runs; a Release test run skips it, loudly.
        Assert.Inconclusive("SKIPPED: the Debug UI is compiled out of a Release build (ADR 0012), so its drawing is not tested in this configuration; the Merge Gate runs Debug.");
        _ = kind;
#endif
    }
#pragma warning restore CS0162

    /// <summary>
    /// Four images (8 by 8 pixels each, baked into a pixel-art atlas by the Content Build, loaded by the launcher's sprite loaders) are drawn by the launcher's 2D Renderer into a 128 by 64 backbuffer for a camera
    /// that is 8 units tall (8 pixels to a unit, a texel two pixels). The texels worked out from the geometry are checked first, then the whole picture against the golden.
    /// </summary>
    private static void SpritesMatchTheGolden(RenderBackendKind kind)
    {
        using var run = LauncherRun.OpenOffscreen(kind, 128, 64, BakeAtlas());
        var assets = run.Host.Game.Assets ?? throw new AssertFailedException("The Game has no Asset Service.");
        assets.Load(new AssetSetRef(AssetId.FromPath("all.set")));

        var camera = AddCamera(run.World);
        _ = camera;
        AddSprite(run.World, "sprites/split", -4, 0, Vector4.One, 0, SpriteFlags.None);
        AddSprite(run.World, "sprites/split", 4, 2.5f, Vector4.One, 0, SpriteFlags.FlipX);
        AddSprite(run.World, "sprites/white", -3, 1.5f, new Vector4(1, 1, 1, 0.5f), 1, SpriteFlags.None);

        var split = new AssetRef<SpriteAsset>(AssetId.FromPath(AtlasPath, "sprites/split"));
        for (var settle = 0; settle < 40 && !(assets.LoadingCount == 0 && assets.IsMountSettled && assets.TryGet(split, out _)); settle++)
        {
            run.Step(1);
        }

        Assert.IsTrue(assets.TryGet(split, out _), "the atlas finished loading: " + assets.GetStatus(split.Id).Message);
        run.Step(2);
        var picture = run.ReadBackbuffer("after the sprites loaded");
        Assert.AreEqual((128, 64), (picture.Width, picture.Height), "the backbuffer has the size of the Surface");

        AssertTexel(picture, 28, 36, (255, 0, 0), 2, "the red half of the first split image");
        AssertTexel(picture, 36, 36, (0, 255, 0), 2, "the green half of the first split image, below the white one");
        AssertTexel(picture, 36, 26, (128, 255, 128), 2, "the half-transparent white over the green half");
        AssertTexel(picture, 44, 16, (128, 128, 255), 2, "the half-transparent white over the blue background");
        AssertTexel(picture, 92, 12, (0, 255, 0), 2, "the left half of the mirrored image is green");
        AssertTexel(picture, 100, 12, (255, 0, 0), 2, "the right half of the mirrored image is red");
        AssertTexel(picture, 2, 2, (0, 0, 255), 0, "the corner is the camera's blue");

        AssertMatchesGolden(picture, "launcher-sprites", kind);
        run.AssertNoDiagnostics();
    }

    private static Entity AddCamera(World world)
    {
        var camera = Camera.Orthographic(4);
        camera.ClearColor = new Vector4(0, 0, 1, 1);
        var entity = world.Create();
        world.Add(entity, camera);
        world.Add(entity, new WorldTransform { Matrix = Matrix4x4.Identity });
        return entity;
    }

    private static void AddSprite(World world, string name, float x, float y, Vector4 tint, int sortLayer, SpriteFlags flags)
    {
        var sprite = Sprite.Create(new AssetRef<SpriteAsset>(AssetId.FromPath(AtlasPath, name)));
        sprite.Tint = tint;
        sprite.SortLayer = sortLayer;
        sprite.Flags = flags;
        sprite.PixelsPerUnit = PicturePixelsPerUnit;
        var entity = world.Create();
        world.Add(entity, sprite);
        world.Add(entity, new WorldTransform { Matrix = Matrix4x4.CreateTranslation(x, y, 0) });
    }

    private static void AssertTexel(LauncherPicture picture, int x, int y, (int R, int G, int B) expected, int tolerance, string what)
    {
        var actual = picture.At(x, y);
        Assert.IsTrue(
            Math.Abs(actual.R - expected.R) <= tolerance && Math.Abs(actual.G - expected.G) <= tolerance && Math.Abs(actual.B - expected.B) <= tolerance,
            $"({x}, {y}), {what}: the texel is {actual} but should be {expected} within {tolerance} per channel");
    }

    // The golden ----------------------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Compares the picture with <c>golden/&lt;name&gt;.png</c> within the tolerances <c>&lt;name&gt;-channel</c> (the largest per-channel difference a texel may have) and <c>&lt;name&gt;-pixel-fraction</c> (the
    /// fraction of texels that may differ by more). A golden is never updated silently: it is written only when a person runs the test with <c>DOTNETGE_RECORD_GOLDENS=1</c>, and the reviewer reads the diff.
    /// </summary>
    private static void AssertMatchesGolden(LauncherPicture picture, string name, RenderBackendKind kind, [CallerFilePath] string callerFile = "")
    {
        var directory = Path.Combine(Path.GetDirectoryName(callerFile)!, "golden");
        var path = Path.Combine(directory, name + ".png");
        if (Environment.GetEnvironmentVariable("DOTNETGE_RECORD_GOLDENS") == "1")
        {
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(path, LauncherPng.Encode(picture.Width, picture.Height, picture.Rgba));
            return;
        }

        if (!File.Exists(path))
        {
            Assert.Fail($"{name}: there is no golden at {path}. Record one by running this test with DOTNETGE_RECORD_GOLDENS=1.");
        }

        var (width, height, golden) = LauncherPng.Decode(File.ReadAllBytes(path));
        Assert.AreEqual((width, height), (picture.Width, picture.Height), $"{name}: the golden has the size of the picture");
        var channel = (int)Tolerance(Path.GetDirectoryName(callerFile)!, name + "-channel");
        var fraction = Tolerance(Path.GetDirectoryName(callerFile)!, name + "-pixel-fraction");
        var differing = 0;
        var largest = 0;
        for (var texel = 0; texel < width * height; texel++)
        {
            var most = 0;
            for (var c = 0; c < 4; c++)
            {
                most = Math.Max(most, Math.Abs(golden[(texel * 4) + c] - picture.Rgba[(texel * 4) + c]));
            }

            largest = Math.Max(largest, most);
            if (most > channel)
            {
                differing++;
            }
        }

        if ((double)differing / (width * height) > fraction)
        {
            var artifacts = Path.Combine(Path.GetTempPath(), "dotnetge-launcher-goldens");
            Directory.CreateDirectory(artifacts);
            var actualPath = Path.Combine(artifacts, $"{name}.{kind}.actual.png");
            File.WriteAllBytes(actualPath, LauncherPng.Encode(picture.Width, picture.Height, picture.Rgba));
            Assert.Fail($"{name} over {kind}: {differing} of {width * height} texels differ from the golden by more than {channel} per channel (largest difference {largest}), above the tolerance '{name}-pixel-fraction' of {fraction:P2}. The actual picture is at {actualPath}.");
        }
    }

    private static double Tolerance(string projectDirectory, string name)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(projectDirectory, "tolerances.json")));
        return document.RootElement.GetProperty("tolerances").GetProperty(name).GetProperty("value").GetDouble();
    }

    // The atlas ----------------------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>Packs and bakes four 8 by 8 images as a pixel-art atlas, the way a Game's build does, and returns the baked files.</summary>
    private static IReadOnlyDictionary<string, byte[]> BakeAtlas()
    {
        var files = new Files()
            .Add("sprites/split.png", Image(Split()))
            .Add("sprites/white.png", Image(Solid(255, 255, 255)))
            .Add("sprites/magenta.png", Image(Solid(255, 0, 255)))
            .Add("sprites/cyan.png", Image(Solid(0, 255, 255)));
        var request = new BakeRequest { TargetProfile = "win-x64", EngineVersion = "0.1.0", TextureCompression = TextureCompression.None };
        foreach (var source in AtlasSources.Expand(AtlasPath, Encoding.UTF8.GetBytes("{ \"preset\": \"pixel\", \"images\": [\"sprites/\"] }"), files))
        {
            request.Sources.Add(source);
        }

        request.Sets.Add(new AssetSetSource("all.set", AtlasPath + "\n"));
        request.Importers.Add(new AtlasImporter(files));
        request.Importers.Add(new SpriteImporter());
        return ContentBaker.Bake(request).Files;
    }

    private static byte[] Image(byte[] rgba) => LauncherPng.Encode(8, 8, rgba);

    private static byte[] Solid(byte r, byte g, byte b)
    {
        var pixels = new byte[8 * 8 * 4];
        for (var i = 0; i < 64; i++)
        {
            pixels[i * 4] = r;
            pixels[(i * 4) + 1] = g;
            pixels[(i * 4) + 2] = b;
            pixels[(i * 4) + 3] = 255;
        }

        return pixels;
    }

    /// <summary>Red in the left four columns, green in the right four.</summary>
    private static byte[] Split()
    {
        var pixels = new byte[8 * 8 * 4];
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                var at = ((y * 8) + x) * 4;
                pixels[at] = (byte)(x < 4 ? 255 : 0);
                pixels[at + 1] = (byte)(x < 4 ? 0 : 255);
                pixels[at + 3] = 255;
            }
        }

        return pixels;
    }

    private sealed class Files : ISourceFiles
    {
        private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);

        public Files Add(string path, byte[] bytes)
        {
            _files[path] = bytes;
            return this;
        }

        public byte[]? Read(string path) => _files.TryGetValue(path, out var bytes) ? bytes : null;

        public IReadOnlyList<string> List(string folder)
        {
            var names = new List<string>();
            foreach (var path in _files.Keys)
            {
                if (path.StartsWith(folder, StringComparison.Ordinal))
                {
                    names.Add(path);
                }
            }

            names.Sort(StringComparer.Ordinal);
            return names;
        }
    }
}

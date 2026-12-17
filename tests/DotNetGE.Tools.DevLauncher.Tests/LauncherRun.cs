using System;
using System.Collections.Generic;
using System.IO;
using DotNetGE.Ecs;
using DotNetGE.Graphics;
using DotNetGE.Gui.Renderer;
using DotNetGE.Hosting;
using DotNetGE.Platform.Desktop;
using DotNetGE.Rhi;
using DotNetGE.Systems;
using DotNetGE.Tools.DevLauncher;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Tests.DevLauncher;

/// <summary>One picture of a launcher Frame, as tightly packed RGBA8 rows whatever order the Backend's backbuffer had its channels in, the first row at the top.</summary>
internal sealed record LauncherPicture(int Width, int Height, byte[] Rgba)
{
    /// <summary>The texel at (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public (byte R, byte G, byte B, byte A) At(int x, int y)
    {
        Assert.IsTrue(x >= 0 && x < Width && y >= 0 && y < Height, $"({x}, {y}) is inside the {Width} by {Height} picture");
        var at = ((y * Width) + x) * 4;
        return (Rgba[at], Rgba[at + 1], Rgba[at + 2], Rgba[at + 3]);
    }
}

/// <summary>
/// The launcher running a Game Module (engine-v1-build/56, showcase-demos/02): the real <see cref="EngineRendering"/> over the Vulkan or Direct3D 12 Backend, the Game's Frames either presented into the
/// desktop Platform Layer's real (hidden) window or, for a picture of an exact size, drawn into the offscreen backbuffer the Graphics Service makes when it does not present. After each Frame the backbuffer
/// the Render Systems drew into is read back. A machine with no adapter of the Backend's API or no SDL3 library leaves the test inconclusive, except that <c>DOTNETGE_REQUIRE_D3D12=1</c> turns a missing
/// Direct3D 12 adapter into a failure.
/// </summary>
internal sealed class LauncherRun : IDisposable
{
    private readonly Sandbox _sandbox;
    private readonly string? _storage;
    private readonly DesktopPlatformLayer? _layer;
    private readonly Probe _probe;
    private readonly SurfaceDescription _offscreenSurface;
    private long _frame;
    private bool _disposed;

    private LauncherRun(Sandbox sandbox, DevHost host, EngineRendering rendering, Probe probe, DesktopPlatformLayer? layer, string? storage, SurfaceDescription offscreenSurface)
    {
        _sandbox = sandbox;
        Host = host;
        Rendering = rendering;
        _probe = probe;
        _layer = layer;
        _storage = storage;
        _offscreenSurface = offscreenSurface;
    }

    /// <summary>The host of the Game Module.</summary>
    public DevHost Host { get; }

    /// <summary>The engine's rendering the launcher made for the Game.</summary>
    public EngineRendering Rendering { get; }

    /// <summary>The Game's one World.</summary>
    public World World => Host.Game.Worlds[0];

    /// <summary>Opens the launcher with its window: the Frames are presented to a hidden window of 320 by 200.</summary>
    public static LauncherRun OpenInWindow(RenderBackendKind kind) => Open(kind, window: true, 0, 0, null);

    /// <summary>
    /// Opens the launcher without a window: the Graphics Service draws into an offscreen backbuffer of <paramref name="width"/> by <paramref name="height"/> texels (RGBA, 8 bits). <paramref name="content"/> is
    /// the baked content the Game's Content Area serves from the start, as <c>--content</c> gives it.
    /// </summary>
    public static LauncherRun OpenOffscreen(RenderBackendKind kind, int width, int height, IReadOnlyDictionary<string, byte[]>? content = null) => Open(kind, window: false, width, height, content);

    /// <summary>Runs <paramref name="count"/> Frames.</summary>
    public void Step(int count)
    {
        for (var i = 0; i < count; i++)
        {
            if (_layer is not null)
            {
                Assert.IsTrue(_layer.Step(), "the layer ran a Frame");
            }
            else
            {
                _frame++;
                Host.Game.Frame(new FrameRequest(TimeSpan.FromMilliseconds(16 * _frame), _offscreenSurface), InputBatch.Empty);
            }
        }
    }

    /// <summary>Reads the backbuffer of the last Frame, as it was after the GUI Renderer drew into it.</summary>
    public LauncherPicture ReadBackbuffer(string when)
    {
        Rendering.Graphics.Device.WaitIdle();
        var readback = _probe.Pixels ?? throw new AssertFailedException("No backbuffer was read " + when + ".");
        Assert.IsTrue(readback.IsComplete, "the readback completed " + when);
        var (width, height) = (_probe.Width, _probe.Height);
        Assert.AreEqual((int)(width * height * 4), readback.Data.Length, "the backbuffer is the size of the Surface " + when);
        var rgba = readback.Data.ToArray();
        switch (Rendering.Graphics.BackbufferFormat)
        {
            case TextureFormat.Bgra8Unorm or TextureFormat.Bgra8UnormSrgb:
                for (var i = 0; i < rgba.Length; i += 4)
                {
                    (rgba[i], rgba[i + 2]) = (rgba[i + 2], rgba[i]);
                }

                break;
            case TextureFormat.Rgba8Unorm or TextureFormat.Rgba8UnormSrgb:
                break;
            default:
                throw new AssertFailedException("Unexpected backbuffer format " + Rendering.Graphics.BackbufferFormat);
        }

        return new LauncherPicture((int)width, (int)height, rgba);
    }

    /// <summary>Waits for the GPU and fails if the Device or the validation layer reported anything.</summary>
    public void AssertNoDiagnostics()
    {
        Rendering.Graphics.Device.WaitIdle();
        var diagnostics = Rendering.Graphics.Device.TakeDiagnostics();
        Assert.AreEqual(0, diagnostics.Count, "no validation or Device diagnostic: " + string.Join("; ", diagnostics));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            if (_layer is not null)
            {
                Host.Game.Shutdown();
            }
        }
        finally
        {
            _layer?.Dispose();
            Rendering.Dispose();
            Host.Dispose();
            _sandbox.Dispose();
            if (_storage is not null && Directory.Exists(_storage))
            {
                Directory.Delete(_storage, recursive: true);
            }
        }
    }

    private static LauncherRun Open(RenderBackendKind kind, bool window, int width, int height, IReadOnlyDictionary<string, byte[]>? content)
    {
        var area = new ReloadableContentArea();
        if (content is not null)
        {
            area.Replace(content);
        }

        var sandbox = new Sandbox();
        DevHost? host = null;
        EngineRendering? rendering = null;
        DesktopPlatformLayer? layer = null;
        string? storage = null;
        try
        {
            sandbox.Build(DevHostTests.MoversSource);
            Probe? probe = null;
            var notes = new List<string>();
            var graphicsOptions = window ? null : new GraphicsOptions { PresentToSurface = false, OffscreenFormat = TextureFormat.Rgba8Unorm };
            host = new DevHost(
                sandbox.ModulePath,
                new GameOptions { ContentArea = area },
                hostComponents: EngineComponents.All,
                hostSystems: game =>
                {
                    rendering = EngineRendering.TryCreate(game, null, notes.Add, kind, validation: true, graphicsOptions: graphicsOptions);
                    if (rendering is null)
                    {
                        return [];
                    }

                    probe = new Probe(rendering.Graphics);
                    return [.. rendering.Systems, probe.System];
                },
                worldReplaced: world => rendering?.UseWorld(world));
            if (rendering is null || probe is null)
            {
                if (kind == RenderBackendKind.D3D12 && Environment.GetEnvironmentVariable("DOTNETGE_REQUIRE_D3D12") == "1")
                {
                    Assert.Fail("DOTNETGE_REQUIRE_D3D12=1 but the Direct3D 12 rendering did not start: " + string.Join(" ", notes));
                }

                Assert.Inconclusive("SKIPPED: " + string.Join(" ", notes));
            }

            if (window)
            {
                storage = Path.Combine(Path.GetTempPath(), "dotnetge-launcher-pixels-" + Guid.NewGuid().ToString("N"));
                layer = new DesktopPlatformLayer(new DesktopOptions { Title = "DotNetGE launcher pixels test", InitialWidth = 320, InitialHeight = 200, Hidden = true, StorageRoot = storage });
                try
                {
                    layer.Attach(host.Game);
                }
                catch (StartupFailedException exception)
                {
                    if (Environment.GetEnvironmentVariable("CI") is "true" or "1")
                    {
                        Assert.Fail("A missing native library fails CI (ADR 0020). " + exception.Message);
                    }

                    Assert.Inconclusive("SKIPPED: the desktop layer could not start: " + exception.Message);
                }
            }

            return new LauncherRun(sandbox, host, rendering, probe, layer, storage, window ? default : new SurfaceDescription(width, height, 1f, 1));
        }
        catch
        {
            layer?.Dispose();
            rendering?.Dispose();
            host?.Dispose();
            sandbox.Dispose();
            if (storage is not null && Directory.Exists(storage))
            {
                Directory.Delete(storage, recursive: true);
            }

            throw;
        }
    }

    /// <summary>Reads the backbuffer back after the GUI Renderer drew into it, in the same Frame.</summary>
    private sealed class Probe(GraphicsService graphics)
    {
        public Readback? Pixels { get; private set; }

        public uint Width { get; private set; }

        public uint Height { get; private set; }

        public SystemDescriptor System => new(
            "Test.ReadBackbuffer",
            Phase.Render,
            (_, _) =>
            {
                if (!graphics.HasBackbuffer)
                {
                    return;
                }

                graphics.SubmitFinished();
                Pixels = graphics.Device.Queue.ReadTexture(graphics.Backbuffer);
                Width = graphics.BackbufferWidth;
                Height = graphics.BackbufferHeight;
            },
            isExclusive: true,
            after: [GuiSystems.DrawSystemName]);
    }
}

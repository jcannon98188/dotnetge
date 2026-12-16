using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.InteropServices;
using DotNetGE.Graphics;
using DotNetGE.Gui;
using DotNetGE.Gui.Layout;
using DotNetGE.Gui.Renderer;
using DotNetGE.Hosting;
using DotNetGE.Platform.Desktop;
using DotNetGE.Rhi;
using DotNetGE.Systems;
using DotNetGE.Tools.DevLauncher;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Tests.DevLauncher;

/// <summary>
/// The engine's rendering of a launcher Game (engine-v1-build/56): the Game runs in the desktop Platform Layer's real (hidden) window, the 2D, 3D and GUI Renderers are made from the engine's built-in shaders with the
/// Vulkan Backend or (engine-v1-build/57) the Direct3D 12 Backend, and a GUI Button in the Game's World reaches the window's backbuffer. The window is resized and minimised the way a user would, and the swapchain recovers
/// with the validation layer (when installed) and the Device's own checks silent. It needs an adapter of the Backend's API and the pinned SDL3 library; with no adapter it is inconclusive, except that
/// <c>DOTNETGE_REQUIRE_D3D12=1</c> turns a missing Direct3D 12 adapter into a failure.
/// </summary>
[TestClass]
public sealed class EngineRenderingTests
{
    private const int ButtonWidth = 120;
    private const int ButtonHeight = 60;

    [TestMethod]
    public void A_GUI_Button_of_the_Game_is_drawn_into_the_window_and_resize_and_minimise_recover_the_swapchain() => RunGameInWindow(RenderBackendKind.Vulkan);

    [TestMethod]
    public void A_GUI_Button_of_the_Game_is_drawn_into_the_window_over_Direct3D_12_and_resize_and_minimise_recover_the_swapchain() => RunGameInWindow(RenderBackendKind.D3D12);

    [TestMethod]
    public void The_backend_option_names_Vulkan_and_Direct3D_12_and_nothing_else()
    {
        Assert.AreEqual(RenderBackendKind.Vulkan, Program.ParseBackend("vulkan"));
        Assert.AreEqual(RenderBackendKind.D3D12, Program.ParseBackend("d3d12"));
        Assert.AreEqual(RenderBackendKind.D3D12, Program.ParseBackend("D3D12"));
        Assert.IsNull(Program.ParseBackend("metal"));
    }

    private static void RunGameInWindow(RenderBackendKind kind)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("The window is driven through user32.");
        }

        using var sandbox = new Sandbox();
        sandbox.Build(DevHostTests.MoversSource);
        EngineRendering? rendering = null;
        Probe? probe = null;
        var notes = new List<string>();
        using var host = new DevHost(
            sandbox.ModulePath,
            new GameOptions { ContentArea = new ReloadableContentArea() },
            hostComponents: EngineComponents.All,
            hostSystems: game =>
            {
                rendering = EngineRendering.TryCreate(game, null, notes.Add, kind, validation: true);
                if (rendering is null)
                {
                    return [];
                }

                probe = new Probe(rendering.Graphics);
                return [.. rendering.Systems, probe.System];
            },
            worldReplaced: world => rendering?.UseWorld(world));
        using var owner = rendering;
        if (rendering is null || probe is null)
        {
            if (kind == RenderBackendKind.D3D12 && Environment.GetEnvironmentVariable("DOTNETGE_REQUIRE_D3D12") == "1")
            {
                Assert.Fail("DOTNETGE_REQUIRE_D3D12=1 but the Direct3D 12 rendering did not start: " + string.Join(" ", notes));
            }

            Assert.Inconclusive("SKIPPED: " + string.Join(" ", notes));
            return;
        }

        var world = host.Game.Worlds[0];
        var root = GuiNodes.CreateRoot(world, 0f, 0f, LayoutStyle.Default);
        var style = LayoutStyle.Default;
        style.Width = Length.Px(ButtonWidth);
        style.Height = Length.Px(ButtonHeight);
        style.FlexShrink = 0f;
        GuiNodes.Create(world, root, GuiRole.Button, style, id: 1);

        var storage = Path.Combine(Path.GetTempPath(), "dotnetge-launcher-render-" + Guid.NewGuid().ToString("N"));
        using var layer = new DesktopPlatformLayer(new DesktopOptions { Title = "DotNetGE launcher rendering test", InitialWidth = 320, InitialHeight = 200, Hidden = true, StorageRoot = storage });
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
            return;
        }

        try
        {
            var platform = host.Game.Services.Get<PlatformService>();
            Step(layer, 3);
            var first = AssertButtonDrawn(rendering, probe, "the first Frames");
            var window = new Win32Window(platform.Request.Surface.Window.Handle);
            Assert.AreNotEqual(0, window.Handle, "the layer reported its native window");

            window.Resize(520, 340);
            Step(layer, 3);
            var resized = AssertButtonDrawn(rendering, probe, "after the window was resized");
            Assert.AreNotEqual(first, resized, "the backbuffer took the new size of the window");

            window.Minimise();
            Step(layer, 3);
            Assert.AreEqual(LifecycleState.Hidden, platform.Request.Lifecycle, "the layer reported the minimised window");
            Assert.IsFalse(rendering.Graphics.HasBackbuffer, "a minimised window has nothing to draw into");

            window.Restore();
            Step(layer, 4);
            AssertButtonDrawn(rendering, probe, "after the window was restored");

            rendering.Graphics.Device.WaitIdle();
            Assert.AreEqual(rendering.Graphics.Device.FrameIndex, rendering.Backend.CompletedFrameCount, "every Frame, including the ones in flight at the resize and the minimise, finished");
            var diagnostics = rendering.Graphics.Device.TakeDiagnostics();
            Assert.AreEqual(0, diagnostics.Count, "no validation or Device diagnostic: " + string.Join("; ", diagnostics));
        }
        finally
        {
            host.Game.Shutdown();
            if (Directory.Exists(storage))
            {
                Directory.Delete(storage, recursive: true);
            }
        }
    }

    private static void Step(DesktopPlatformLayer layer, int frames)
    {
        for (var i = 0; i < frames; i++)
        {
            Assert.IsTrue(layer.Step(), "the layer ran a Frame");
        }
    }

    /// <summary>Reads the last Frame's backbuffer: the Button's top-left is the theme's blue-grey and the opposite corner is the Service's black clear. Returns the size.</summary>
    private static (uint Width, uint Height) AssertButtonDrawn(EngineRendering rendering, Probe probe, string when)
    {
        rendering.Graphics.Device.WaitIdle();
        var pixels = probe.Pixels ?? throw new AssertFailedException("No backbuffer was read " + when + ".");
        Assert.IsTrue(pixels.IsComplete, when);
        var (width, height) = (probe.Width, probe.Height);
        Assert.AreEqual((int)(width * height * 4), pixels.Data.Length, "the backbuffer is the size of the Surface " + when);
        var order = rendering.Graphics.BackbufferFormat is TextureFormat.Bgra8Unorm or TextureFormat.Bgra8UnormSrgb ? (Red: 2, Blue: 0)
            : rendering.Graphics.BackbufferFormat is TextureFormat.Rgba8Unorm or TextureFormat.Rgba8UnormSrgb ? (Red: 0, Blue: 2)
            : throw new AssertFailedException("Unexpected backbuffer format " + rendering.Graphics.BackbufferFormat);

        var data = pixels.Data.Span;
        var inside = ((20 * (int)width) + 20) * 4;
        var outside = ((((int)height * 9 / 10) * (int)width) + ((int)width * 9 / 10)) * 4;
        Assert.AreEqual(0, data[outside + order.Red] + data[outside + 1] + data[outside + order.Blue], "outside the Button the Service's black clear shows " + when);
        Assert.IsTrue(data[inside + order.Blue] > data[inside + order.Red] + 10, $"inside the Button the dark Theme's blue-grey shows {when} (red {data[inside + order.Red]}, blue {data[inside + order.Blue]})");
        return (width, height);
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

    /// <summary>A window moved by user32 as a person would: resized, minimised and restored.</summary>
    [SuppressMessage("Interoperability", "SYSLIB1054:Use LibraryImportAttribute", Justification = "A test helper that calls two Win32 functions.")]
    private sealed class Win32Window(nint handle)
    {
        private const uint SwpNoMove = 0x0002;
        private const uint SwpNoZOrder = 0x0004;
        private const uint SwpNoActivate = 0x0010;
        private const int SwShowMinNoActive = 7;
        private const int SwShowNoActivate = 4;
        private const int SwRestore = 9;

        public nint Handle { get; } = handle;

        public void Resize(int width, int height) => SetWindowPos(Handle, 0, 0, 0, width, height, SwpNoMove | SwpNoZOrder | SwpNoActivate);

        public void Minimise()
        {
            // The test's window opens hidden; a hidden window is not minimised by the window manager, so it is shown (without taking focus) first.
            ShowWindow(Handle, SwShowNoActivate);
            ShowWindow(Handle, SwShowMinNoActive);
        }

        public void Restore()
        {
            ShowWindow(Handle, SwRestore);
            ShowWindow(Handle, SwShowNoActivate);
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowWindow(nint window, int command);
    }
}

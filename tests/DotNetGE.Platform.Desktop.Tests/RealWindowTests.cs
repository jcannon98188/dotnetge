using System;
using System.IO;
using System.Linq;
using System.Threading;
using DotNetGE.Bindings.Sdl3;
using DotNetGE.Hosting;
using DotNetGE.Platform.Desktop;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Platform.Desktop.Tests;

/// <summary>
/// The one test that opens a visible window on the machine's real video driver (the window system), reports its Surface and takes input through
/// SDL's queue. It needs a desktop session, so it runs only when <c>DOTNETGE_REAL_WINDOW=1</c> (the Merge Gate sets it for win-x64). Pressing real
/// keys cannot be automated here, so the keys it delivers are pushed into SDL's queue: that is the path a hardware key press takes from there on.
/// </summary>
[TestClass]
public sealed unsafe class RealWindowTests
{
    public static bool Enabled => Environment.GetEnvironmentVariable("DOTNETGE_REAL_WINDOW") == "1";

    [TestMethod]
    public void A_real_window_opens_reports_its_Surface_and_delivers_input()
    {
        if (!Enabled)
        {
            Assert.Inconclusive("SKIPPED: set DOTNETGE_REAL_WINDOW=1 on a machine with a desktop session to open a real window.");
        }

        Sdl3Requirement.Require();
        var root = Path.Combine(Path.GetTempPath(), "dngeg-real-" + Guid.NewGuid().ToString("N"));
        using var game = new RecordingGame();
        using var layer = new DesktopPlatformLayer(new DesktopOptions { Title = "DotNetGE real window test", InitialWidth = 480, InitialHeight = 320, StorageRoot = root });
        try
        {
            layer.Attach(game.Game);
            for (var i = 0; i < 20; i++)
            {
                layer.Step();
                Thread.Sleep(10);
            }

            var surface = game.Frames[^1].Surface;
            Assert.IsTrue(layer.Window != null);
            Assert.IsTrue(surface.Width > 0 && surface.Height > 0, $"the window has a Surface: {surface.Width}x{surface.Height}");
            Assert.IsTrue(surface.DisplayScale > 0f);
            Console.WriteLine($"real window: video driver {Sdl3Loader.CurrentVideoDriver()}, Surface {surface.Width}x{surface.Height} scale {surface.DisplayScale} orientation {surface.Orientation} dpi {surface.PhysicalDpi}");

            var key = new SDL_Event();
            key.key.type = SDL_EventType.SDL_EVENT_KEY_DOWN;
            key.key.scancode = SDL_Scancode.SDL_SCANCODE_SPACE;
            key.key.key = 0x20;
            key.key.down = 1;
            Assert.AreNotEqual((byte)0, Sdl3.SDL_PushEvent(&key));
            layer.Step();

            Assert.IsTrue(game.Frames.SelectMany(f => f.Of(InputEventKind.KeyDown)).Any(e => e.A == 44), "the key arrived in a Frame");
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}

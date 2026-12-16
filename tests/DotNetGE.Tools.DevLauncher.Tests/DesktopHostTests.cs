using System;
using System.Globalization;
using System.Linq;
using DotNetGE.Hosting;
using DotNetGE.Platform.Desktop;
using DotNetGE.Tools.DevLauncher;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Tests.DevLauncher;

/// <summary>The launcher's own loop: a module hosted in the desktop Platform Layer (on SDL's dummy video driver, so no display is needed) is reloaded between two of the layer's Frames.</summary>
[TestClass]
public sealed class DesktopHostTests
{
    [TestMethod]
    public void A_module_reloaded_between_two_Frames_of_the_desktop_layer_continues_at_the_same_Frame()
    {
        using var sandbox = new Sandbox();
        sandbox.Build(DevHostTests.MoversSource);
        using var host = new DevHost(sandbox.ModulePath);
        using var layer = new DesktopPlatformLayer(new DesktopOptions { Title = "DotNetGE dev launcher test", VideoDriver = "dummy" });
        try
        {
            layer.Attach(host.Game);
            for (var i = 0; i < 3; i++)
            {
                Assert.IsTrue(layer.Step());
            }
        }
        catch (StartupFailedException exception)
        {
            var message = "The desktop layer could not start (is the pinned SDL3 library beside the test binary? eng/Sdl3Native.targets): " + exception.Message;
            if (Environment.GetEnvironmentVariable("CI") is "true" or "1")
            {
                Assert.Fail("A missing native library fails CI (ADR 0020). " + message);
            }

            Assert.Inconclusive("SKIPPED: " + message);
            return;
        }

        var frame = Sandbox.FrameOf(host);
        sandbox.Build(DevHostTests.MoversSource.Replace("position.X += velocity.Dx;", "position.X += velocity.Dx * 3;", StringComparison.Ordinal));
        var result = host.Reload();
        Assert.IsTrue(result.Succeeded, result.Error);
        Assert.AreEqual(frame, Sandbox.FrameOf(host));
        for (var i = 0; i < 2; i++)
        {
            Assert.IsTrue(layer.Step());
        }

        Assert.AreEqual(frame + 2, Sandbox.FrameOf(host));
        var moves = sandbox.LogLines("move ").Select(l => float.Parse(l.AsSpan(5), CultureInfo.InvariantCulture)).ToArray();
        Assert.IsTrue(moves[^1] - moves[^6] >= 3f, "the new build's System ran in the desktop layer's Frames");
    }
}

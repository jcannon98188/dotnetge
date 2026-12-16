using System.Globalization;
using System.Runtime.Versioning;
using DotNetGE.Hosting;
using DotNetGE.Platform.Browser;

[assembly: SupportedOSPlatform("browser")]

namespace CrateDash.BrowserLauncher;

/// <summary>
/// The browser Launcher of Crate Dash (ADR 0006, ADR 0029): the Game, started through <see cref="BrowserHost"/>, which returns at once while the Worker Host drives the Game's Frames.
/// Every thirtieth Frame it puts <c>crate-dash:frame:N:tick:T</c> in the window title (N the Frame, T the Hero's round clock), which the page reads back: that is how the browser lane
/// proves the Frame loop, the rules and the physics all run in the published Mono AOT build. A player's keys and the HUD's button reach the Game through the Shim like any other input.
/// </summary>
internal static class Program
{
    private static CrateDashHost? s_host;
    private static int s_frame;

    private static int Main()
    {
        s_host = new CrateDashHost(CrateDashHost.DefaultOptions(), new CrateDashOptions { OnInput = Title });
        BrowserHost.Start(s_host.Game);
        return 0;
    }

    private static void Title(PlatformService platform)
    {
        var frame = s_frame++;
        if (frame % 30 != 0 || s_host is null)
        {
            return;
        }

        var hero = s_host.FindHero();
        var ticks = hero.IsNull ? 0 : s_host.Game.World.Get<Hero>(hero).Ticks;
        platform.SetWindowTitle($"crate-dash:frame:{frame.ToString(CultureInfo.InvariantCulture)}:tick:{ticks.ToString(CultureInfo.InvariantCulture)}");
    }
}

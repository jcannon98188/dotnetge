using System;
using System.Runtime.Versioning;
using DotNetGE.Hosting;
using DotNetGE.Platform.Browser;
using DotNetGE.Rhi;
using DotNetGE.Systems;

// A browser Launcher in its smallest real shape (ADR 0006, ADR 0022): a Game, the requirements it declares as assembly attributes (the generator merges them with
// the Backend's and the build publishes the result as the Boot Manifest) and BrowserHost.Start, which returns at once while the Worker Host drives the Game.
[assembly: SupportedOSPlatform("browser")]
[assembly: RequireFeature(Feature.DepthClipControl, Optional = true)]
[assembly: RequireLimit(Limit.MaxBindGroups, 4)]

namespace DotNetGE.Launcher.Browser.Smoke;

/// <summary>
/// The Game the browser lane publishes with Mono AOT and runs in headless Chromium. Every thirtieth Frame it puts <c>smoke:frame:N</c> in the window title (the
/// page reads the title back, which proves the Frame loop, the Platform Commands and the Shim all work in the published build). With <c>--allocate-mib N</c> it
/// first takes N MiB of managed memory and keeps it, which grows the WebAssembly linear memory: the lane uses that to prove its memory budget check fails a build
/// that goes over.
/// </summary>
internal static class Program
{
    private static byte[]? s_ballast;

    private static int Main(string[] args)
    {
        var allocate = Array.IndexOf(args, "--allocate-mib");
        if (allocate >= 0 && allocate + 1 < args.Length && int.TryParse(args[allocate + 1], out var mib) && mib > 0)
        {
            s_ballast = new byte[mib * 1024 * 1024];
            s_ballast[^1] = 1;
        }

        PlatformService? platform = null;
        var frame = 0;
        var game = new Game(
        [
            new SystemDescriptor("Smoke", Phase.Input, (_, _) =>
            {
                if (frame % 30 == 0)
                {
                    platform!.SetWindowTitle($"smoke:frame:{frame}");
                }

                frame++;
            }),
        ]);
        platform = game.Services.Get<PlatformService>();
        BrowserHost.Start(game);
        return 0;
    }
}

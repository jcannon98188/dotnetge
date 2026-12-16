using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using DotNetGE.Net;
using DotNetGE.Platform.Headless;

namespace CrateDash.DedicatedServer;

/// <summary>
/// The dedicated Server of Crate Dash (ADR 0005, ADR 0029): a headless Launcher that runs the rules in real time and tells its Clients the world over UDP (or, with
/// <c>--transport websocket</c>, over a WebSocket a browser can reach). <c>--address</c> picks where it listens, <c>--frames N</c> ends the run after N Fixed Updates' worth of time,
/// and <c>--self-test</c> runs a Client in the same process against the Server over a real socket and checks that what the Client holds down moves the Hero everyone sees.
/// </summary>
internal static class Program
{
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(1000.0 / CrateDashHost.Hz);

    private static int Main(string[] args)
    {
        var transport = TransportKind.Udp;
        string? address = null;
        var maxFrames = long.MaxValue;
        var selfTest = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--transport" when i + 1 < args.Length && args[i + 1] is "udp" or "websocket":
                    transport = args[++i] == "udp" ? TransportKind.Udp : TransportKind.WebSocket;
                    break;
                case "--address" when i + 1 < args.Length:
                    address = args[++i];
                    break;
                case "--frames" when i + 1 < args.Length && long.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out maxFrames):
                    i++;
                    break;
                case "--self-test":
                    selfTest = true;
                    break;
                default:
                    Console.Error.WriteLine("Usage: CrateDash.Server [--transport udp|websocket] [--address <address>] [--frames <count>] [--self-test]");
                    return 2;
            }
        }

        address ??= transport == TransportKind.Udp ? "udp://0.0.0.0:7777" : "ws://0.0.0.0:7778/";
        return selfTest ? SelfTest(transport, address) : Serve(transport, address, maxFrames);
    }

    private static NetworkServerOptions ServerOptions() => new() { Components = CrateDashHost.Components, Messages = GeneratedNetMessages.All };

    private static NetworkClientOptions ClientOptions() => new() { Components = CrateDashHost.Components, Messages = GeneratedNetMessages.All };

    private static int Serve(TransportKind kind, string address, long maxFrames)
    {
        using var net = new NetworkServer(NetTransports.Create(kind), ServerOptions());
        using var host = new CrateDashHost(CrateDashHost.DefaultOptions(), new CrateDashOptions { LocalInput = false, Server = net });
        var layer = new HeadlessPlatformLayer();
        layer.Run(host.Game);
        net.Listen(address);
        Console.WriteLine($"crate-dash-server: listening on {address}");

        var clock = Stopwatch.StartNew();
        var last = TimeSpan.Zero;
        for (long frames = 0; frames < maxFrames && !layer.QuitRequested; frames++)
        {
            Thread.Sleep(Tick);
            var now = clock.Elapsed;
            layer.Step(now - last);
            last = now;
        }

        var hero = host.Game.World.Get<Hero>(host.FindHero());
        Console.WriteLine($"crate-dash-server: stopped, round tick {hero.Ticks.ToString(CultureInfo.InvariantCulture)}");
        return 0;
    }

    private static int SelfTest(TransportKind kind, string address)
    {
        // A client reaches the server by its own address: the wildcard a server listens on is not one a client can connect to.
        var connect = address.Replace("0.0.0.0", "127.0.0.1", StringComparison.Ordinal);
        using var serverNet = new NetworkServer(NetTransports.Create(kind), ServerOptions());
        using var server = new CrateDashHost(CrateDashHost.DefaultOptions(), new CrateDashOptions { LocalInput = false, Server = serverNet });
        var serverLayer = new HeadlessPlatformLayer();
        serverLayer.Run(server.Game);
        serverNet.Listen(address);

        using var clientNet = new NetworkClient(NetTransports.Create(kind), ClientOptions());
        using var client = new CrateDashClient(CrateDashHost.DefaultOptions(), clientNet, localInput: false);
        var clientLayer = new HeadlessPlatformLayer();
        clientLayer.Run(client.Game);
        clientNet.Connect(connect);

        var clock = Stopwatch.StartNew();
        var last = TimeSpan.Zero;
        var startX = float.NaN;
        var driving = false;
        var deadline = TimeSpan.FromSeconds(12);
        Visual? seen = null;
        float serverX = 0;
        while (clock.Elapsed < deadline)
        {
            Thread.Sleep(Tick);
            var now = clock.Elapsed;
            var step = now - last;
            last = now;
            serverLayer.Step(step);
            clientLayer.Step(step);

            serverX = server.Game.World.Get<DotNetGE.Physics2D.Pose2D>(server.FindHero()).Position.X;
            if (!driving && clientNet.State == NetworkClientState.Joined && client.HeroState() is not null)
            {
                driving = true;
                startX = serverX;
                client.Drive(1);
            }

            if (driving)
            {
                foreach (var visual in client.Visuals())
                {
                    if (visual.Kind == VisualKind.Hero)
                    {
                        seen = visual;
                    }
                }

                // The Hero runs at 6 m/s for a second or so, then stops at the wall at 10 m or when the key is let go: either way it has gone a good way.
                if (serverX - startX > 3f && seen is { } hero && Math.Abs(hero.X - serverX) < 1.5f)
                {
                    Console.WriteLine($"crate-dash-server: self-test ok over {kind}: the Client drove the Hero {(serverX - startX).ToString("F1", CultureInfo.InvariantCulture)} m and saw it at {hero.X.ToString("F1", CultureInfo.InvariantCulture)}");
                    return 0;
                }
            }
        }

        Console.Error.WriteLine($"crate-dash-server: self-test failed over {kind}: client {clientNet.State}, driving {driving}, server hero x {serverX.ToString(CultureInfo.InvariantCulture)} (from {startX.ToString(CultureInfo.InvariantCulture)}), client saw {(seen is null ? "nothing" : seen.Value.X.ToString(CultureInfo.InvariantCulture))}");
        return 1;
    }
}

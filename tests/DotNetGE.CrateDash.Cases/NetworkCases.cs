using System;
using System.Linq;
using DotNetGE.Ecs;
using DotNetGE.Net;
using DotNetGE.Physics2D;
using DotNetGE.Platform.Headless;
using DotNetGE.Testing.Cases;

namespace CrateDash.Cases;

/// <summary>
/// Crate Dash over a network (ADR 0005): a Server runs the rules, and a Client that runs none of them is told the world, sends what its player holds down and sees the Hero move. Both
/// run on headless layers joined by a loopback network on virtual clocks, so a Case is exact and repeatable.
/// </summary>
public static class NetworkCases
{
    private static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(1000.0 / CrateDashHost.Hz);

    private sealed class Pair : IDisposable
    {
        private readonly LoopbackNetwork _network = new(null, 1);
        private readonly NetworkServer _serverNet;
        private readonly NetworkClient _clientNet;
        private readonly HeadlessPlatformLayer _serverLayer = new();
        private readonly HeadlessPlatformLayer _clientLayer = new();

        public Pair()
        {
            _serverNet = new NetworkServer(_network.CreateTransport(), new NetworkServerOptions { Components = CrateDashHost.Components, Messages = global::CrateDash.GeneratedNetMessages.All });
            Server = new CrateDashHost(CrateDashHost.DefaultOptions(), new CrateDashOptions { LocalInput = false, Server = _serverNet });
            _serverLayer.Run(Server.Game);
            _serverNet.Listen("server");

            _clientNet = new NetworkClient(_network.CreateTransport(), new NetworkClientOptions { Components = CrateDashHost.Components, Messages = global::CrateDash.GeneratedNetMessages.All });
            Client = new CrateDashClient(CrateDashHost.DefaultOptions(), _clientNet, localInput: false);
            _clientLayer.Run(Client.Game);
            _clientNet.Connect("server");
        }

        public CrateDashHost Server { get; }

        public CrateDashClient Client { get; }

        public NetworkClient ClientNet => _clientNet;

        public void Step(int frames = 1)
        {
            for (var i = 0; i < frames; i++)
            {
                _network.Advance(Frame);
                _serverLayer.Step(Frame);
                _clientLayer.Step(Frame);
            }
        }

        public float ServerHeroX() => Server.Game.World.Get<Pose2D>(Server.FindHero()).Position.X;

        public Visual? ClientHero()
        {
            foreach (var visual in Client.Visuals())
            {
                if (visual.Kind == VisualKind.Hero)
                {
                    return visual;
                }
            }

            return null;
        }

        public void Dispose()
        {
            Client.Dispose();
            _clientNet.Dispose();
            Server.Dispose();
            _serverNet.Dispose();
        }
    }

    [Case]
    public static void A_Client_joins_and_is_told_the_arena_and_the_Hero()
    {
        using var pair = new Pair();

        pair.Step(60);

        Assert.True(pair.ClientNet.State == NetworkClientState.Joined, "the Client joined: " + pair.ClientNet.State);
        var visuals = pair.Client.Visuals();
        Assert.Equal(1, visuals.Count(v => v.Kind == VisualKind.Hero));
        Assert.Equal(3, visuals.Count(v => v.Kind == VisualKind.Wall));
        Assert.True(pair.Client.HeroState() is not null, "the Hero's state arrived");
    }

    [Case]
    public static void What_the_Client_holds_down_moves_the_Hero_on_the_Server_and_the_Client_sees_it()
    {
        using var pair = new Pair();
        pair.Step(30);
        var start = pair.ServerHeroX();

        pair.Client.Drive(1);
        pair.Step(50);
        pair.Client.Drive(0);
        pair.Step(30);

        // A second of 6 m/s is 6 m (less the network's lag in being asked), and the Hero stops when the key is let go.
        var x = pair.ServerHeroX();
        Assert.True(x - start > 4f && x - start < 6.5f, "the Server's Hero ran " + (x - start) + " m");
        var seen = pair.ClientHero();
        Assert.True(seen is not null, "the Client sees the Hero");
        Assert.True(Math.Abs(seen!.Value.X - x) < 0.01f, "the Client sees the Hero at " + seen.Value.X + " and the Server has it at " + x);
    }

    [Case]
    public static void A_restart_asked_by_the_Client_is_done_by_the_Server()
    {
        using var pair = new Pair();
        pair.Step(60);
        Assert.Equal(0, pair.Server.Game.World.Get<Hero>(pair.Server.FindHero()).Restarts);

        pair.Client.Drive(0, restart: true);
        pair.Step(30);

        Assert.Equal(1, pair.Server.Game.World.Get<Hero>(pair.Server.FindHero()).Restarts);
        Assert.Equal(1, pair.Client.HeroState()?.Restarts);
    }
}

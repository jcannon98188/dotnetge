using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Ecs;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Net.Cases;

/// <summary>
/// The convergence property of Replication (ADR 0005) over the real Transports, on the machine's loopback interface: a Server and its Clients, each its own
/// Game, end up holding the same replicated state whatever the Server does to its World, with the packets crossing a UDP socket or a WebSocket instead of the
/// in-process loopback. They cannot run in a browser, which has neither a listening socket nor UDP, so there they are skipped.
/// </summary>
public static class SocketConvergenceCases
{
    private const int SeedEntities = 300;
    private const int ChurnFrames = 240;

    [Case]
    public static void Clients_converge_to_the_Server_over_UDP()
    {
        SkipInBrowser();
        Run(() => new UdpTransport(), "udp://127.0.0.1:" + SocketRig.FreeUdpPort(), clients: 2, CaseSeed.Use());
    }

    [Case]
    public static void Clients_converge_to_the_Server_over_UDP_that_loses_packets()
    {
        SkipInBrowser();
        var seed = CaseSeed.Use();
        var transports = 0;
        Run(
            () => new UdpTransport(new UdpTransportOptions { SimulatedLossRate = 0.2, SimulatedSeed = (int)(seed & 0x7FFFFFFF) + ++transports }),
            "udp://127.0.0.1:" + SocketRig.FreeUdpPort(),
            clients: 2,
            seed);
    }

    [Case]
    public static void Clients_converge_to_the_Server_over_WebSocket()
    {
        SkipInBrowser();
        Run(() => new WebSocketTransport(), "ws://127.0.0.1:" + SocketRig.FreeTcpPort() + "/", clients: 2, CaseSeed.Use());
    }

    private static void SkipInBrowser()
    {
        if (OperatingSystem.IsBrowser())
        {
            Assert.Skip("a browser can neither listen for a Client nor open a UDP socket");
        }
    }

    private static void Run(Func<ITransport> makeTransport, string address, int clients, ulong seed)
    {
        var random = new SeededRandom(seed);
        using var rig = new SocketRig(makeTransport, address, clients);
        var world = rig.Server.World;
        var live = new List<Entity>();

        // A full state too large for one packet, so it has to cross the reliable Channel in pieces.
        for (var i = 0; i < SeedEntities; i++)
        {
            var entity = world.Create();
            world.Add(entity, new Position { X = i, Y = -i });
            world.Add(entity, new Health { Value = i });
            world.Add(entity, new Name { Value = world.Text.Create("entity number " + i) });
            live.Add(entity);
        }

        Assert.True(rig.RunUntil(rig.Converged), $"[seed {seed}] the Clients did not receive the Server's full state: {Describe(rig)}");

        for (var frame = 0; frame < ChurnFrames; frame++)
        {
            var edits = random.NextInt(4);
            for (var e = 0; e < edits; e++)
            {
                ConvergenceCases.Mutate(world, live, ref random);
            }

            rig.StepOne();
        }

        Assert.True(rig.RunUntil(rig.Converged), $"[seed {seed}] the Clients did not converge after the churn: {Describe(rig)}");
        Assert.True(Rig.Describe(rig.Server.World).Count > 0, "the Server still has replicated Entities");
    }

    private static string Describe(SocketRig rig)
    {
        var server = Rig.Describe(rig.Server.World);
        return string.Join("; ", rig.Clients.Select((client, i) => $"client {i} holds {Rig.Describe(client.World).Count} of {server.Count} Entities"));
    }
}

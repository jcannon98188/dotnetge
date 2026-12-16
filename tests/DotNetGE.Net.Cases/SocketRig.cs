using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using DotNetGE.Hosting;
using DotNetGE.Platform.Headless;

namespace DotNetGE.Net.Cases;

/// <summary>
/// A Server and some Clients, each its own Game on its own headless layer, joined by a real Transport over the machine's loopback interface (ADR 0005,
/// ADR 0020). The Games still run on virtual clocks, one Frame of about 60 Hz at a time, but the packets cross a real socket, so each Frame is followed by a
/// moment of real time for them to arrive. It is the integration seam of the real Transports: the same replication Cases the loopback runs, over the wire.
/// </summary>
internal sealed class SocketRig : IDisposable
{
    private readonly List<Node> _clients = [];

    /// <summary>Creates the Server, listening at <paramref name="address"/>, and <paramref name="clients"/> Clients that have started to connect to it.</summary>
    /// <param name="makeTransport">Makes one Transport, for the Server and for each Client.</param>
    /// <param name="address">Where the Server listens and the Clients connect.</param>
    /// <param name="clients">How many Clients join.</param>
    public SocketRig(Func<ITransport> makeTransport, string address, int clients)
    {
        var server = new NetworkServer(makeTransport(), new NetworkServerOptions { Components = GeneratedComponents.All, Messages = GeneratedNetMessages.All });
        Server = Make(new Game(server.Systems));
        Server.Server = server;
        server.Attach(Server.Game);
        server.Listen(address);

        for (var i = 0; i < clients; i++)
        {
            var net = new NetworkClient(makeTransport(), new NetworkClientOptions { Components = GeneratedComponents.All, Messages = GeneratedNetMessages.All });
            var node = Make(new Game(net.Systems));
            node.Client = net;
            net.Attach(node.Game);
            net.Connect(address);
            _clients.Add(node);
        }
    }

    public Node Server { get; }

    public IReadOnlyList<Node> Clients => _clients;

    /// <summary>Runs one Frame of every Game, the Server first, then gives the packets a moment of real time to cross the socket.</summary>
    public void StepOne()
    {
        Server.Layer.Step(Rig.Frame);
        foreach (var client in _clients)
        {
            client.Layer.Step(Rig.Frame);
        }

        Thread.Sleep(1);
    }

    /// <summary>Whether every Client holds exactly the Server's replicated state.</summary>
    public bool Converged() => _clients.All(c => Rig.Describe(c.World).SequenceEqual(Rig.Describe(Server.World)));

    /// <summary>Steps until <paramref name="done"/> holds, giving up after <paramref name="maxFrames"/> Frames; says whether it held.</summary>
    public bool RunUntil(Func<bool> done, int maxFrames = 3000)
    {
        for (var i = 0; i < maxFrames; i++)
        {
            if (done())
            {
                return true;
            }

            StepOne();
        }

        return done();
    }

    public void Dispose()
    {
        foreach (var client in _clients)
        {
            client.Dispose();
        }

        Server.Dispose();
    }

    /// <summary>A UDP port nobody is using at the moment.</summary>
    public static int FreeUdpPort()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.LocalEndPoint!).Port;
    }

    /// <summary>A TCP port nobody is using at the moment.</summary>
    public static int FreeTcpPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    private static Node Make(Game game)
    {
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);
        return new Node(game, layer);
    }
}

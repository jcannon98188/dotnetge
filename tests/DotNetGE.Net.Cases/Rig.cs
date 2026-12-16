using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Platform.Headless;
using DotNetGE.Systems;

namespace DotNetGE.Net.Cases;

/// <summary>One Game on a headless layer with its half of the networking: the Server or a Client.</summary>
public sealed class Node : IDisposable
{
    internal Node(Game game, HeadlessPlatformLayer layer)
    {
        Game = game;
        Layer = layer;
    }

    public Game Game { get; }

    public HeadlessPlatformLayer Layer { get; }

    public World World => Game.World;

    public NetworkServer? Server { get; internal set; }

    public NetworkClient? Client { get; internal set; }

    public void Dispose()
    {
        Server?.Dispose();
        Client?.Dispose();
        Game.Dispose();
    }
}

/// <summary>
/// A Server and some Clients, each its own Game on its own headless layer, joined by a loopback network (ADR 0005, ADR 0020). Everything runs on virtual
/// clocks, one Frame of about 60 Hz at a time, so a Case is exact and repeatable: the network and every layer advance together in <see cref="Step"/>.
/// </summary>
public sealed class Rig : IDisposable
{
    /// <summary>One Frame of 60 Hz.</summary>
    public static readonly TimeSpan Frame = TimeSpan.FromTicks(166_667);

    private readonly List<Node> _clients = [];
    private readonly NetworkClientOptions _clientOptions;

    /// <summary>Creates the Server, listening at "server", and <paramref name="clients"/> Clients that have started to connect.</summary>
    public Rig(int clients = 1, LoopbackOptions? network = null, int seed = 1, NetworkServerOptions? server = null, NetworkClientOptions? client = null, IEnumerable<SystemDescriptor>? serverSystems = null)
    {
        Network = new LoopbackNetwork(network, seed);
        server ??= new NetworkServerOptions();
        server.Components ??= GeneratedComponents.All;
        server.Messages ??= GeneratedNetMessages.All;
        _clientOptions = client ?? new NetworkClientOptions();
        _clientOptions.Components ??= GeneratedComponents.All;
        _clientOptions.Messages ??= GeneratedNetMessages.All;

        var serverNet = new NetworkServer(Network.CreateTransport(), server);
        Server = Make(new Game([.. serverNet.Systems, .. serverSystems ?? []]));
        Server.Server = serverNet;
        serverNet.Attach(Server.Game);
        serverNet.Listen("server");

        for (var i = 0; i < clients; i++)
        {
            AddClient(autoConnect: true);
        }
    }

    public LoopbackNetwork Network { get; }

    public Node Server { get; }

    public IReadOnlyList<Node> Clients => _clients;

    public NetworkServer Net => Server.Server!;

    /// <summary>Creates another Client with the options the Rig was given.</summary>
    public Node AddClient(bool autoConnect = true, NetworkClientOptions? options = null)
    {
        options ??= new NetworkClientOptions
        {
            BuildId = _clientOptions.BuildId,
            Components = _clientOptions.Components,
            Messages = _clientOptions.Messages,
            Timeout = _clientOptions.Timeout,
            KeepAliveInterval = _clientOptions.KeepAliveInterval,
            RetryDelay = _clientOptions.RetryDelay,
            AutoRejoin = _clientOptions.AutoRejoin,
            InputComponents = _clientOptions.InputComponents,
            Prediction = _clientOptions.Prediction,
        };
        var net = new NetworkClient(Network.CreateTransport(), options);
        var node = Make(new Game(net.Systems));
        node.Client = net;
        net.Attach(node.Game);
        if (autoConnect)
        {
            net.Connect("server");
        }

        _clients.Add(node);
        return node;
    }

    /// <summary>Advances the network and then every Game by one Frame.</summary>
    public void Step(int frames = 1)
    {
        for (var i = 0; i < frames; i++)
        {
            StepOne();
        }
    }

    /// <summary>Advances the network and then every Game by one Frame, the Server first.</summary>
    public void StepOne()
    {
        Network.Advance(Frame);
        Server.Layer.Step(Frame);
        foreach (var client in _clients)
        {
            client.Layer.Step(Frame);
        }
    }

    /// <summary>
    /// Lets <paramref name="stall"/> of real time pass during which <paramref name="client"/> does not run, as if its Platform Layer had stalled: the network, the Server and the other Clients keep
    /// going Frame by Frame, and in the last of those Frames the stalled Client is handed the whole <paramref name="stall"/> at once, so the Fixed Update catch-up cap drops the ticks it owes beyond the cap
    /// and it ends up that many ticks behind the Server (a stall that only the stalled Client lived through would leave it nearly in step with a Server that did not move).
    /// </summary>
    public void Hitch(Node client, TimeSpan stall)
    {
        var frames = Math.Max(1, (int)Math.Round(stall / Frame));
        for (var i = 0; i < frames; i++)
        {
            Network.Advance(Frame);
            Server.Layer.Step(Frame);
            foreach (var other in _clients)
            {
                if (!ReferenceEquals(other, client))
                {
                    other.Layer.Step(Frame);
                }
                else if (i == frames - 1)
                {
                    other.Layer.Step(stall);
                }
            }
        }
    }

    /// <summary>Steps until <paramref name="done"/> holds, giving up after <paramref name="maxFrames"/> Frames; says whether it held.</summary>
    public bool RunUntil(Func<bool> done, int maxFrames = 600)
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

    private static Node Make(Game game)
    {
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);
        return new Node(game, layer);
    }

    /// <summary>The replicated state of a World by Network Id, in a form two Worlds can be compared in: the Entity ids differ between sides, the Network Ids do not.</summary>
    public static SortedDictionary<uint, string> Describe(World world)
    {
        var all = new SortedDictionary<uint, string>();
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            var identified = archetype.Has(NetworkId.Descriptor);
            if (!identified && !IsReplicated(archetype))
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                for (var i = 0; i < chunk.Count; i++)
                {
                    // An Entity that is replicated but has no Network Id yet has not been seen by the network: it counts as state the Clients cannot have.
                    var key = identified ? world.Get<NetworkId>(chunk.Entities[i]).Value : uint.MaxValue - (uint)all.Count;
                    all[key] = Describe(world, chunk.Entities[i]);
                }
            }
        }

        return all;
    }

    private static bool IsReplicated(Archetype archetype)
    {
        foreach (var type in archetype.Types)
        {
            if (type.IsReplicated)
            {
                return true;
            }
        }

        return false;
    }

    private static string Describe(World world, Entity entity)
    {
        var parts = new List<string>();
        if (world.TryGet(entity, out Position position))
        {
            parts.Add($"Position({position.X},{position.Y})");
        }

        if (world.TryGet(entity, out Health health))
        {
            parts.Add($"Health({health.Value})");
        }

        if (world.TryGet(entity, out Follows follows))
        {
            parts.Add($"Follows({(follows.Target.IsNull ? "none" : world.IsAlive(follows.Target) && world.TryGet(follows.Target, out NetworkId target) ? target.Value.ToString() : "unidentified")})");
        }

        if (world.TryGet(entity, out Name name))
        {
            parts.Add($"Name({(world.Text.TryGet(name.Value, out var text) ? text.Text : "?")})");
        }

        if (world.TryGet(entity, out Visible _))
        {
            parts.Add("Visible");
        }

        return string.Join(" ", parts);
    }

    /// <summary>The replicated state of the Server's World by Network Id.</summary>
    public SortedDictionary<uint, string> ServerState() => Describe(Server.World);

    /// <summary>The replicated state of a Client's World by Network Id.</summary>
    public static SortedDictionary<uint, string> ClientState(Node client) => Describe(client.World);

    /// <summary>Whether every Client holds exactly the Server's replicated state.</summary>
    public bool Converged() => Clients.All(c => ClientState(c).SequenceEqual(ServerState()));
}

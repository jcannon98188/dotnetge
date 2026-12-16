using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DotNetGE.Ecs;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Net.Cases;

/// <summary>
/// The convergence property of Replication (ADR 0005): whatever the Server does to its World, and however badly the network loses, delays and reorders
/// packets, once the Server stops changing things every Client ends up holding exactly the Server's replicated state.
/// </summary>
public static class ConvergenceCases
{
    private const int FixedSeeds = 12;
    private const int ChurnFrames = 360;
    private const int MaxSettleFrames = 2400;

    [Case]
    public static void Clients_converge_to_the_Server_over_a_lossy_reordering_network_under_random_churn()
    {
        var seeds = new List<ulong>();
        for (ulong seed = 1; seed <= FixedSeeds; seed++)
        {
            seeds.Add(seed);
        }

        seeds.Add(CaseSeed.Use());
        foreach (var seed in seeds)
        {
            Run(seed, clients: 2, ChurnFrames);
        }
    }

    [Case]
    public static void Clients_converge_when_the_network_is_far_worse()
    {
        var seed = CaseSeed.Use();
        Run(seed, clients: 3, ChurnFrames, new LoopbackOptions
        {
            Latency = TimeSpan.FromMilliseconds(120),
            Jitter = TimeSpan.FromMilliseconds(120),
            LossRate = 0.4,
            ReorderRate = 0.4,
            MaxPacketSize = 300,
        });
    }

    [Case]
    public static void The_lossy_network_really_loses_and_reorders_packets()
    {
        using var rig = new Rig(clients: 1, network: Hostile(), seed: 3);
        var entity = rig.Server.World.Create();
        rig.Server.World.Add(entity, new Health { Value = 0 });
        for (var i = 0; i < 120; i++)
        {
            rig.Server.World.Get<Health>(entity).Value++;
            rig.StepOne();
        }

        Assert.True(rig.Network.UnreliableLost > 0, "packets were lost");
        Assert.True(rig.Network.UnreliableSent > rig.Network.UnreliableLost, "and others got through");
    }

    [Case]
    public static void The_comparison_notices_a_Client_that_disagrees()
    {
        using var rig = new Rig();
        var entity = rig.Server.World.Create();
        rig.Server.World.Add(entity, new Health { Value = 1 });
        Assert.False(rig.Converged(), "before the Client has heard anything, they disagree");
        Assert.True(rig.RunUntil(rig.Converged), "after it has, they agree");

        Assert.True(rig.Clients[0].Client!.TryGetEntity(rig.Server.World.Get<NetworkId>(entity).Value, out var mirrored), "mirrored");
        rig.Clients[0].World.Get<Health>(mirrored).Value = 99;

        Assert.False(rig.Converged(), "a Client holding a different value is noticed");
    }

    private static LoopbackOptions Hostile() => new()
    {
        Latency = TimeSpan.FromMilliseconds(40),
        Jitter = TimeSpan.FromMilliseconds(30),
        LossRate = 0.15,
        ReorderRate = 0.2,
        MaxPacketSize = 512,
    };

    private static void Run(ulong seed, int clients, int churnFrames, LoopbackOptions? network = null)
    {
        var random = new SeededRandom(seed);
        using var rig = new Rig(clients, network ?? Hostile(), (int)(seed & 0x7FFFFFFF));
        var world = rig.Server.World;
        var live = new List<Entity>();

        for (var frame = 0; frame < churnFrames; frame++)
        {
            var edits = random.NextInt(4);
            for (var e = 0; e < edits; e++)
            {
                Mutate(world, live, ref random);
            }

            rig.StepOne();
        }

        var converged = rig.RunUntil(rig.Converged, MaxSettleFrames);
        if (!converged)
        {
            var server = rig.ServerState();
            var diff = new StringBuilder();
            for (var i = 0; i < rig.Clients.Count; i++)
            {
                var client = Rig.ClientState(rig.Clients[i]);
                diff.Append(" client ").Append(i).Append(": ").Append(client.Count).Append(" of ").Append(server.Count).Append(" Entities");
                var wrong = server.Where(p => !client.TryGetValue(p.Key, out var value) || value != p.Value).Take(3).Select(p => $"#{p.Key} server '{p.Value}' client '{(client.TryGetValue(p.Key, out var v) ? v : "<missing>")}'");
                diff.Append(" [").Append(string.Join("; ", wrong)).Append(']');
                diff.Append(" extra ").Append(client.Keys.Count(k => !server.ContainsKey(k))).Append(';');
            }

            Assert.Fail($"[seed {seed}] the Clients did not converge within {MaxSettleFrames} Frames:{diff}");
        }

        Assert.True(rig.Network.UnreliableLost > 0, $"[seed {seed}] the network lost nothing, so this proved little");
    }

    // One random edit to the Server's World. A reference to an Entity that is about to be destroyed is cleared first: the Server's own World stays valid.
    internal static void Mutate(World world, List<Entity> live, ref SeededRandom random)
    {
        switch (random.NextInt(8))
        {
            case 0 or 1:
                var entity = world.Create();
                if (random.NextInt(3) != 0)
                {
                    world.Add(entity, new Position { X = random.NextInt(1000) - 500, Y = random.NextInt(1000) });
                }

                if (random.NextInt(2) == 0)
                {
                    world.Add(entity, new Health { Value = random.NextInt(100) });
                }

                if (random.NextInt(5) == 0)
                {
                    world.Add<Visible>(entity);
                }

                if (random.NextInt(5) == 0)
                {
                    world.Add(entity, new Name { Value = world.Text.Create("n" + random.NextInt(1000)) });
                }

                if (random.NextInt(4) == 0)
                {
                    world.Add(entity, new Private { Secret = random.NextInt(100) });
                }

                if (!world.Has<Position>(entity) && !world.Has<Health>(entity) && !world.Has<Visible>(entity) && !world.Has<Name>(entity))
                {
                    world.Add(entity, new Health { Value = 0 });
                }

                live.Add(entity);
                break;
            case 2 when live.Count > 0:
                var doomed = live[random.NextInt(live.Count)];
                live.Remove(doomed);
                ClearReferencesTo(world, live, doomed);
                world.Destroy(doomed);
                break;
            case 3 when live.Count > 0:
                var moved = live[random.NextInt(live.Count)];
                if (world.Has<Position>(moved))
                {
                    world.Get<Position>(moved).X += random.NextInt(10) - 5;
                }

                break;
            case 4 when live.Count > 0:
                var hurt = live[random.NextInt(live.Count)];
                if (world.Has<Health>(hurt))
                {
                    world.Get<Health>(hurt).Value = random.NextInt(1000);
                }
                else
                {
                    world.Add(hurt, new Health { Value = 1 });
                }

                break;
            case 5 when live.Count > 1:
                var follower = live[random.NextInt(live.Count)];
                var target = live[random.NextInt(live.Count)];
                if (follower != target)
                {
                    if (world.Has<Follows>(follower))
                    {
                        world.Get<Follows>(follower).Target = target;
                    }
                    else
                    {
                        world.Add(follower, new Follows { Target = target });
                    }
                }

                break;
            case 6 when live.Count > 0:
                var changed = live[random.NextInt(live.Count)];
                if (world.Has<Health>(changed) && random.NextInt(2) == 0)
                {
                    world.Remove<Health>(changed);
                }
                else if (world.Has<Name>(changed))
                {
                    world.Get<Name>(changed).Value = world.Text.Create("renamed " + random.NextInt(1000));
                }

                break;
            case 7 when live.Count > 0:
                var cleared = live[random.NextInt(live.Count)];
                if (world.Has<Follows>(cleared))
                {
                    world.Remove<Follows>(cleared);
                }

                break;
        }
    }

    private static void ClearReferencesTo(World world, List<Entity> live, Entity doomed)
    {
        foreach (var other in live)
        {
            if (world.Has<Follows>(other) && world.Get<Follows>(other).Target == doomed)
            {
                world.Get<Follows>(other).Target = default;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Net.Cases;

/// <summary>A target that walks along X by <see cref="Step"/> every tick, so where it was at any tick is known without asking the Server: it is the oracle.</summary>
[Component]
public partial struct Drifter
{
    public float Step;
}

/// <summary>The one rule the lag compensation Cases need: a scripted target. It is not in a Prediction Set, so no Client ever runs it.</summary>
public static class ScriptedTarget
{
    [System(Phase.FixedUpdate)]
    public static void Drift(ref Position position, in Drifter drifter)
    {
        position.X += drifter.Step;
    }
}

/// <summary>
/// Server-side lag compensation (ADR 0005): a hit is checked against the Components of the tick the shooter was looking at, not the tick the Server is at when the shot arrives. The target walks one unit per tick, so
/// the oracle for where it was at tick T is <c>100 + (T - spawn tick)</c>; the Server's history, a shooter on a slow network and a shooter who lies about the tick all have to agree with it.
/// </summary>
public static class LagCompensationCases
{
    private const float Origin = 100;

    [Case]
    public static void The_history_answers_every_tick_in_its_window_with_where_the_target_was_then()
    {
        var seed = CaseSeed.Use();
        var random = new SeededRandom(seed);
        using var arena = new Arena(TimeSpan.Zero, depth: 24, clients: 0);
        var lag = arena.Lag;
        var multiTickFrames = 0;
        for (var i = 0; i < 100; i++)
        {
            var before = arena.Net.Tick;
            arena.Rig.Server.Layer.Step(TimeSpan.FromTicks(Rig.Frame.Ticks * (1 + random.NextInt(3))));
            if (arena.Net.Tick - before > 1)
            {
                multiTickFrames++;
            }
        }

        Assert.True(multiTickFrames > 10, $"[seed {seed}] Frames that ran several Fixed Updates were part of the run ({multiTickFrames})");
        var oldest = lag.OldestTick;
        var newest = lag.NewestTick;
        Assert.Equal(arena.Net.Tick, newest, $"[seed {seed}] the newest recorded tick is the Server's own");
        Assert.Equal(24, lag.Count, $"[seed {seed}] the history holds exactly its depth");
        Assert.Equal(newest - 23, oldest, $"[seed {seed}] every tick in the window was recorded, also the ones in the middle of a Frame");
        for (var tick = oldest; tick <= newest; tick++)
        {
            Assert.True(lag.Contains(tick), $"[seed {seed}] tick {tick} is recorded");
            Assert.True(lag.TryGet<Position>(arena.TargetNetId, tick, out var then), $"[seed {seed}] tick {tick} is in the window");
            Assert.Equal(arena.Expected(tick), then.X, $"[seed {seed}] tick {tick}: where the target was");
            Assert.True(lag.TryGet<Position>(arena.Target, tick, out var byEntity), $"[seed {seed}] tick {tick}: by Entity");
            Assert.Equal(then.X, byEntity.X, $"[seed {seed}] tick {tick}: the Entity and its Network Id name the same thing");
        }

        Assert.False(lag.TryGet<Position>(arena.TargetNetId, oldest - 1, out _), $"[seed {seed}] one tick before the window is refused");
        Assert.False(lag.TryResolve(oldest - 1, out _), $"[seed {seed}] and so is resolving it");
        Assert.True(lag.TryGet<Position>(arena.TargetNetId, newest + 50, out var future), $"[seed {seed}] a tick that has not happened yet is answered");
        Assert.Equal(arena.Expected(newest), future.X, $"[seed {seed}] with the newest state there is, never one from the future");
        Assert.Throws<ArgumentException>(() => lag.TryGet<Stamina>(arena.TargetNetId, newest, out _));

        var world = arena.Rig.Server.World;
        var destroyedAt = arena.Net.Tick;
        world.Destroy(arena.Target);
        arena.Rig.Step(3);
        Assert.True(lag.TryGet<Position>(arena.TargetNetId, destroyedAt, out var gone), $"[seed {seed}] the Entity that has since been destroyed can still be asked for by its Network Id");
        Assert.Equal(arena.Expected(destroyedAt), gone.X, $"[seed {seed}] where it was before it was destroyed");
        Assert.False(lag.TryGet<Position>(arena.TargetNetId, arena.Net.Tick, out _), $"[seed {seed}] and it is not there after");
    }

    [Case]
    public static void A_hit_checked_at_the_tick_the_shooter_saw_hits_where_the_current_position_misses()
    {
        var seed = CaseSeed.Use();
        foreach (var milliseconds in new[] { 50, 100, 200 })
        {
            using var arena = new Arena(TimeSpan.FromMilliseconds(milliseconds), depth: 64, clients: 1);
            var shooter = arena.Rig.Clients[0];
            Assert.True(shooter.Client!.TryGetEntity(arena.TargetNetId, out var mirror), $"[seed {seed}] {milliseconds} ms: the shooter sees the target");
            var inbox = new List<ReceivedMessage<Fire>>();
            var shots = 0;
            var compensatedHits = 0;
            var plainHits = 0;
            for (var frame = 0; frame < 240; frame++)
            {
                if (frame % 4 == 0 && shooter.Client.LastServerTick > arena.SpawnTick)
                {
                    var seen = shooter.World.Get<Position>(mirror).X;
                    Assert.True(shooter.Client.Send(new Fire { ViewTick = shooter.Client.LastServerTick, AimX = seen }), $"[seed {seed}] {milliseconds} ms: the shot was sent");
                }

                arena.Rig.StepOne();
                inbox.Clear();
                arena.Rig.Net.TakeMessages(inbox);
                foreach (var shot in inbox)
                {
                    shots++;
                    var fire = shot.Message;
                    Assert.True(arena.Lag.TryGet<Position>(arena.Target, fire.ViewTick, out var then), $"[seed {seed}] {milliseconds} ms: tick {fire.ViewTick} is in the history");
                    Assert.Equal(arena.Expected(fire.ViewTick), then.X, $"[seed {seed}] {milliseconds} ms: the rewound target is where the oracle says it was at tick {fire.ViewTick}");
                    Assert.Equal(then.X, fire.AimX, $"[seed {seed}] {milliseconds} ms: the shooter aimed at what it saw");
                    if (Math.Abs(then.X - fire.AimX) < 0.5f)
                    {
                        compensatedHits++;
                    }

                    if (Math.Abs(arena.Rig.Server.World.Get<Position>(arena.Target).X - fire.AimX) < 0.5f)
                    {
                        plainHits++;
                    }
                }
            }

            Assert.True(shots >= 40, $"[seed {seed}] {milliseconds} ms: enough shots arrived ({shots})");
            Assert.Equal(shots, compensatedHits, $"[seed {seed}] {milliseconds} ms: every shot at what the shooter saw is a hit once rewound");
            Assert.Equal(0, plainHits, $"[seed {seed}] {milliseconds} ms: the same shots all miss against where the target is now, which is the lag lag compensation exists to remove");
        }
    }

    [Case]
    public static void A_shooter_who_names_a_tick_outside_what_it_could_have_seen_gets_no_advantage()
    {
        var seed = CaseSeed.Use();
        using var arena = new Arena(TimeSpan.FromMilliseconds(100), depth: 32, clients: 1);
        var shooter = arena.Rig.Clients[0];
        var inbox = new List<ReceivedMessage<Fire>>();
        var honest = 0;
        var stale = 0;
        var future = 0;
        for (var frame = 0; frame < 200; frame++)
        {
            if (frame % 4 == 0 && shooter.Client!.LastServerTick > arena.SpawnTick)
            {
                var view = shooter.Client.LastServerTick;
                Assert.True(shooter.Client.Send(new Fire { ViewTick = view, AimX = arena.Expected(view) }), "honest shot sent");
                Assert.True(shooter.Client.Send(new Fire { ViewTick = 1, AimX = arena.Expected(arena.SpawnTick + 1) }), "stale shot sent");
                Assert.True(shooter.Client.Send(new Fire { ViewTick = view + 1000, AimX = arena.Expected(view + 1000) }), "future shot sent");
            }

            arena.Rig.StepOne();
            inbox.Clear();
            arena.Rig.Net.TakeMessages(inbox);
            foreach (var shot in inbox)
            {
                var fire = shot.Message;
                var current = arena.Rig.Server.World.Get<Position>(arena.Target).X;
                var found = arena.Lag.TryGet<Position>(arena.Target, fire.ViewTick, out var then);
                if (fire.ViewTick == 1)
                {
                    stale++;
                    Assert.False(found, $"[seed {seed}] a tick older than the history is refused, however old the shooter says it is");
                }
                else if (fire.ViewTick > arena.Net.Tick)
                {
                    future++;
                    Assert.True(found, $"[seed {seed}] a tick in the future is answered");
                    Assert.True(then.X <= current, $"[seed {seed}] with the state of the newest tick, which is not where the shooter says the target will be ({then.X} at most {current})");
                    Assert.True(Math.Abs(then.X - fire.AimX) > 0.5f, $"[seed {seed}] so aiming at the future position misses");
                }
                else
                {
                    honest++;
                    Assert.True(found, $"[seed {seed}] the honest shot is in the history");
                    Assert.True(Math.Abs(then.X - fire.AimX) < 0.5f, $"[seed {seed}] and hits");
                }
            }
        }

        Assert.True(honest >= 30 && stale >= 30 && future >= 30, $"[seed {seed}] every kind of shot was checked ({honest}, {stale}, {future})");
    }

    /// <summary>A Server with lag compensation on, optionally some Clients, and the scripted target.</summary>
    private sealed class Arena : IDisposable
    {
        public Arena(TimeSpan latency, int depth, int clients)
        {
            Rig = new Rig(
                clients,
                new LoopbackOptions { Latency = latency },
                7,
                server: new NetworkServerOptions { LagCompensationTicks = depth },
                serverSystems: GeneratedSystems.All);
            Assert.True(Rig.RunUntil(() => Rig.Net.Clients.Count == clients), "the Clients joined");
            var world = Rig.Server.World;
            Target = world.Create();
            world.Add(Target, new Position { X = Origin });
            world.Add(Target, new Drifter { Step = 1 });
            SpawnTick = Net.Tick;
            var netId = 0u;
            Assert.True(Rig.RunUntil(() => (netId = world.TryGet(Target, out NetworkId id) ? id.Value : 0) != 0 && Rig.Clients.All(c => c.Client!.TryGetEntity(netId, out _))), "the target reached the Clients");
            TargetNetId = netId;
        }

        public Rig Rig { get; }

        public NetworkServer Net => Rig.Net;

        public LagCompensation Lag => Rig.Net.LagCompensation!;

        public Entity Target { get; }

        public uint TargetNetId { get; }

        /// <summary>The Server's tick when the target was created: the tick after it is the first it was in a state.</summary>
        public long SpawnTick { get; }

        /// <summary>Where the target was at the end of <paramref name="tick"/>, from the script alone: one unit per tick since it was created.</summary>
        public float Expected(long tick) => Origin + (tick - SpawnTick);

        public void Dispose() => Rig.Dispose();
    }
}

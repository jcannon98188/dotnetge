using System;
using System.Collections.Generic;
using System.Threading;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Systems;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Platform.Headless.Cases;

/// <summary>The tick-driven Game host: who calls it, which thread it runs on, Worlds, Services and the Phase order (ADR 0001, ADR 0016).</summary>
public static class HostCases
{
    private static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(20);

    [Case]
    public static void Run_returns_at_once_and_runs_no_Frame_until_the_layer_is_stepped()
    {
        var trace = new List<string>();
        using var game = new Game(Probe.Systems(trace));
        var layer = new HeadlessPlatformLayer();

        layer.Run(game);

        Assert.Equal(0, trace.Count, "Run does not run Frames");
        Assert.Equal(0L, layer.FrameCount);
        layer.Step(Frame);
        Assert.Equal(1L, layer.FrameCount);
        Assert.True(trace.Count > 0, "Step runs a Frame");
    }

    [Case]
    public static void The_Game_thread_is_whichever_thread_calls_Frame()
    {
        var seen = new List<int>();
        var options = new GameOptions { Executor = new SerialExecutor() };
        var systems = new[] { new SystemDescriptor("Probe.Update", Phase.Update, (_, _) => seen.Add(Environment.CurrentManagedThreadId)) };
        using var game = new Game(systems, options);
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);

        layer.Step(Frame);
        Assert.SequenceEqual([Environment.CurrentManagedThreadId], seen);

        if (!ParallelExecutor.IsSupported)
        {
            return; // Single-threaded runtimes (Mono WASM) have only the one thread to call Frame from.
        }

        // Another thread takes over: the Game was created on this thread and has no affinity to it.
        var other = 0;
        var thread = new Thread(() =>
        {
            other = Environment.CurrentManagedThreadId;
            layer.Step(Frame);
        });
        thread.Start();
        thread.Join();

        Assert.NotEqual(Environment.CurrentManagedThreadId, other);
        Assert.SequenceEqual([Environment.CurrentManagedThreadId, other], seen);
    }

    [Case]
    public static void A_Frame_started_while_another_is_running_is_refused()
    {
        InvalidOperationException? refused = null;
        HeadlessPlatformLayer? layer = null;
        var systems = new[]
        {
            new SystemDescriptor("Probe.Update", Phase.Update, (_, _) =>
            {
                try
                {
                    layer!.Step(Frame);
                }
                catch (InvalidOperationException error)
                {
                    refused = error;
                }
            }),
        };
        using var game = new Game(systems, new GameOptions { Executor = new SerialExecutor() });
        layer = new HeadlessPlatformLayer();
        layer.Run(game);

        layer.Step(Frame);

        Assert.NotNull(refused, "re-entrant Frame");
        layer.Step(Frame); // The refusal left the Game usable.
    }

    [Case]
    public static void A_Frame_Request_earlier_than_the_previous_one_is_refused()
    {
        using var game = new Game([]);
        var surface = new SurfaceDescription(640, 480);
        game.Frame(new FrameRequest(TimeSpan.FromSeconds(2), surface), InputBatch.Empty);

        Assert.Throws<ArgumentOutOfRangeException>(() => game.Frame(new FrameRequest(TimeSpan.FromSeconds(1), surface), InputBatch.Empty));
        game.Frame(new FrameRequest(TimeSpan.FromSeconds(2), surface), InputBatch.Empty);
    }

    [Case]
    public static void A_Frame_runs_Input_then_the_Fixed_Updates_then_Update_then_Render()
    {
        using var probe = new Probe();
        probe.Layer.Step(Frame);
        probe.Layer.Step(Frame);
        probe.Layer.Step(Frame);

        probe.Trace.Clear();
        probe.Layer.Step(TimeSpan.FromMilliseconds(40));

        Assert.Equal("I F F U R", probe.Take());
    }

    [Case]
    public static void Startup_runs_once_before_the_first_Input_and_Shutdown_runs_once_when_asked()
    {
        using var probe = new Probe();

        probe.Layer.Step(Frame);
        probe.Layer.Step(Frame);
        Assert.Equal("S I U R I F U R", probe.Take());

        probe.Game.Shutdown();
        probe.Game.Shutdown();
        Assert.Equal("X", probe.Take());
    }

    [Case]
    public static void Systems_of_a_Phase_run_in_their_World_s_Schedule_order()
    {
        var order = new List<string>();
        var systems = new[]
        {
            new SystemDescriptor("Order.Second", Phase.Update, (_, _) => order.Add("second"), after: ["First"]),
            new SystemDescriptor("Order.First", Phase.Update, (_, _) => order.Add("first")),
        };
        using var game = new Game(systems);
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);

        layer.Step(Frame);

        Assert.SequenceEqual(["first", "second"], order);
    }

    [Case]
    public static void Two_Worlds_run_in_one_Game_independently()
    {
        // World A spawns one Entity per Fixed Update; World B spawns one per Frame in Update and none in a Fixed Update.
        var options = new GameOptions { FixedUpdatesPerSecond = 50, Executor = new SerialExecutor() };
        var worldA = new[] { new SystemDescriptor("A.Spawn", Phase.FixedUpdate, (world, _) => world.Create(), isExclusive: true) };
        var worldB = new[] { new SystemDescriptor("B.Spawn", Phase.Update, (world, _) => world.Create(), isExclusive: true) };
        using var game = new Game(worldA, options);
        var other = game.AddWorld(worldB);
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);

        layer.Step(Frame);
        for (var i = 0; i < 4; i++)
        {
            layer.Step(TimeSpan.FromMilliseconds(40));
        }

        Assert.Equal(2, game.Worlds.Count);
        Assert.True(ReferenceEquals(game.World, game.Worlds[0]) && ReferenceEquals(other, game.Worlds[1]), "the default World is first");
        Assert.Equal(8, game.World.EntityCount, "four 40 ms Frames at 50 Hz are eight Fixed Updates");
        Assert.Equal(5, other.EntityCount, "five Frames are five Updates");
    }

    [Case]
    public static void Each_World_has_its_own_Schedule_and_Entities_with_no_cross_talk()
    {
        var trace = new List<string>();
        var options = new GameOptions { Executor = new SerialExecutor() };
        using var game = new Game([new SystemDescriptor("Left.Update", Phase.Update, (_, _) => trace.Add("left"))], options);
        var right = game.AddWorld([new SystemDescriptor("Right.Update", Phase.Update, (_, _) => trace.Add("right"))]);
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);

        var entity = game.World.Create();
        layer.Step(Frame);

        Assert.SequenceEqual(["left", "right"], trace);
        Assert.True(game.World.IsAlive(entity), "the Entity lives in its own World");
        Assert.Equal(0, right.EntityCount);
        Assert.Equal(1, game.World.EntityCount);
    }

    [Case]
    public static void A_World_added_after_the_Game_started_runs_its_Startup_at_the_next_Frame()
    {
        var trace = new List<string>();
        var options = new GameOptions { Executor = new SerialExecutor() };
        using var game = new Game([new SystemDescriptor("Early.Startup", Phase.Startup, (_, _) => trace.Add("early"))], options);
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);
        layer.Step(Frame);

        game.AddWorld([new SystemDescriptor("Late.Startup", Phase.Startup, (_, _) => trace.Add("late"))]);
        layer.Step(Frame);
        layer.Step(Frame);

        Assert.SequenceEqual(["early", "late"], trace);
    }

    [Case]
    public static void Services_are_shared_by_every_World_and_found_by_type()
    {
        using var game = new Game([]);
        var shared = new Counter();

        game.Services.Add(shared);

        Assert.True(ReferenceEquals(shared, game.Services.Get<Counter>()), "the registered instance");
        Assert.True(game.Services.TryGet<Counter>(out var found) && ReferenceEquals(found, shared), "TryGet finds it");
        Assert.False(game.Services.TryGet<Probe>(out _), "an unregistered type is not found");
        Assert.Throws<InvalidOperationException>(() => game.Services.Get<Probe>());
        Assert.Throws<InvalidOperationException>(() => game.Services.Add(new Counter()));
    }

    [Case]
    public static void Systems_in_every_World_reach_the_same_Service_instance()
    {
        var counter = new Counter();
        var options = new GameOptions { Executor = new SerialExecutor() };
        SystemDescriptor[] Count(string name) => [new SystemDescriptor(name, Phase.Update, (_, _) => counter.Value++)];
        using var game = new Game(Count("One.Count"), options);
        game.AddWorld(Count("Two.Count"));
        game.Services.Add(counter);
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);

        layer.Step(Frame);
        layer.Step(Frame);

        Assert.Equal(4, game.Services.Get<Counter>().Value);
    }

    [Case]
    public static void The_time_Service_reports_the_Frame_Request_time_and_never_a_clock()
    {
        using var probe = new Probe(new GameOptions { FixedUpdatesPerSecond = 50 });
        var time = probe.Game.Services.Get<TimeService>();
        Assert.Equal(0L, time.FrameCount);

        probe.Layer.Step(TimeSpan.FromMilliseconds(100)); // The first Frame: no elapsed time yet.
        Assert.Equal(1L, time.FrameCount);
        Assert.Equal(TimeSpan.Zero, time.Delta);
        Assert.Equal(TimeSpan.FromMilliseconds(100), time.Timestamp);

        probe.Layer.Step(TimeSpan.FromMilliseconds(70));
        Assert.Equal(2L, time.FrameCount);
        Assert.Equal(TimeSpan.FromMilliseconds(70), time.Delta, "the Variable Update sees the real elapsed time");
        Assert.Equal(TimeSpan.FromMilliseconds(170), time.Timestamp);
        Assert.Equal(3L, time.FixedUpdateCount, "70 ms is three 20 ms steps");
        Assert.Equal(TimeSpan.FromMilliseconds(60), time.FixedElapsed);
        Assert.Near(0.02, time.FixedDeltaSeconds, 1e-12);
        Assert.Near(0.5, time.InterpolationAlpha, 1e-9);
    }

    [Case]
    public static void Fixed_Update_Systems_see_the_count_and_Variable_Update_Systems_see_the_Frame_s_delta()
    {
        var seen = new List<string>();
        TimeService? time = null;
        var systems = new[]
        {
            new SystemDescriptor("T.Fixed", Phase.FixedUpdate, (_, _) => seen.Add($"F{time!.FixedUpdateCount}@{time.FixedElapsed.TotalMilliseconds}")),
            new SystemDescriptor("T.Update", Phase.Update, (_, _) => seen.Add($"U{time!.Delta.TotalMilliseconds}")),
        };
        using var game = new Game(systems, new GameOptions { FixedUpdatesPerSecond = 50, Executor = new SerialExecutor() });
        time = game.Services.Get<TimeService>();
        var layer = new HeadlessPlatformLayer();
        layer.Run(game);

        layer.Step(Frame);
        layer.Step(TimeSpan.FromMilliseconds(45));

        Assert.SequenceEqual(["U0", "F1@20", "F2@40", "U45"], seen);
    }

    [Case]
    public static void A_disposed_Game_refuses_Frames()
    {
        var game = new Game([]);
        game.Dispose();
        game.Dispose();

        Assert.Throws<ObjectDisposedException>(() => game.Frame(new FrameRequest(TimeSpan.Zero, new SurfaceDescription(1, 1)), InputBatch.Empty));
    }

    private sealed class Counter
    {
        public int Value { get; set; }
    }
}

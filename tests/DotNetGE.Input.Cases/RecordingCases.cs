using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Hosting;
using DotNetGE.Platform.Headless;
using DotNetGE.Recordings;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Input.Cases;

/// <summary>Recordings of Input Batches drive Actions deterministically in a headless Game (ADR 0020, ADR 0031).</summary>
public static class RecordingCases
{
    /// <summary>A session that presses keys, moves the pointer and uses a gamepad, over 600 ms of virtual time in uneven Frames.</summary>
    private static Rig RunSession(Rig? existing = null)
    {
        var rig = existing ?? new Rig();
        rig.Step(0);
        rig.KeyDown(33, Keys.Space);
        rig.KeyUp(91, Keys.Space);
        rig.KeyDown(110, Keys.W);
        rig.KeyDown(130, Keys.D);
        rig.Tap(171, 174, Keys.Enter);
        rig.PointerMove(180, 100, 100);
        rig.PointerMove(200, 130, 90);
        rig.KeyUp(250, Keys.W);
        rig.KeyUp(250, Keys.D);
        rig.KeyDown(300, Keys.Up);
        rig.PadConnect(310, 1);
        rig.PadAxis(320, 1, 0, 20000);
        rig.PadButton(330, 1, 0, true);
        rig.PadAxis(400, 1, 0, 0);
        rig.PadButton(405, 1, 0, false);
        rig.KeyUp(420, Keys.Up);
        foreach (var frame in new[] { 17, 23, 41, 7, 60, 33, 95, 20, 20, 44, 100, 80, 60 })
        {
            rig.Step(frame);
        }

        return rig;
    }

    private static ReplayResult Replay(Recording recording, out TestGame replayed, string bindings = TestBindings.Defaults)
    {
        TestGame? game = null;
        var result = RecordingReplayer.Replay(
            recording,
            options =>
            {
                game = new TestGame(options, bindings: bindings);
                return game.Game;
            },
            GeneratedComponents.All);
        replayed = game!;
        return result;
    }

    [Case]
    public static void A_recorded_session_replays_to_the_same_Actions_in_every_Fixed_Update_and_Frame()
    {
        using var rig = RunSession();
        var recording = rig.Record();

        var result = Replay(recording, out var replayed);
        using var _ = replayed.Game;

        Assert.True(result.Succeeded, result.Mismatch?.Detail);
        Assert.Equal(recording.Frames.Count, result.FramesReplayed);
        Assert.Equal(recording.Frames.Count, result.CheckpointsVerified);
        Assert.SequenceEqual(rig.Ticks, replayed.Ticks, "Fixed Updates");
        Assert.SequenceEqual(rig.Frames, replayed.Frames, "Variable Updates");
        Assert.Equal(rig.Host.Avatar, replayed.Avatar);

        var avatar = rig.Host.Avatar;
        Assert.Equal(2, avatar.Jumps);
        Assert.Equal(2, avatar.Confirms); // Enter, and the gamepad's South button which Menu.Confirm shares with Gameplay.Jump
        Assert.NotEqual(0, avatar.MoveX);
        Assert.NotEqual(0, avatar.LookX);
        Assert.NotEqual(0, avatar.Throttle);
    }

    [Case]
    public static void A_Recording_written_and_read_back_replays_the_same_way()
    {
        using var rig = RunSession();
        var bytes = rig.Record().ToBytes();

        var read = Recording.FromBytes(bytes);
        var result = Replay(read, out var replayed);
        using var _ = replayed.Game;

        Assert.True(result.Succeeded, result.Mismatch?.Detail);
        Assert.SequenceEqual(rig.Ticks, replayed.Ticks);
        Assert.SequenceEqual(bytes, read.ToBytes());
    }

    [Case]
    public static void The_World_hash_covers_the_Actions_so_different_Bindings_do_not_replay()
    {
        using var rig = RunSession();
        var recording = rig.Record();

        // Jump on Enter instead of Space: the same Input Batches now press Jump at other times, and the checkpoints notice.
        var rebound = TestBindings.Defaults.Replace("\"id\": \"kb\", \"control\": \"key:Space\"", "\"id\": \"kb\", \"control\": \"key:Enter\"", StringComparison.Ordinal);
        Assert.NotEqual(TestBindings.Defaults, rebound);
        var result = Replay(recording, out var replayed, rebound);
        using var _ = replayed.Game;

        Assert.False(result.Succeeded, "a Game with other Bindings must not replay a Recording of the first");
        Assert.NotNull(result.Mismatch);
    }

    [Case]
    public static void A_Recording_of_the_Input_Batches_is_the_same_whatever_the_Action_State_is_asked()
    {
        // Reading Actions in Systems never changes what a Game records or how it replays: two Games fed the same session see the same everything.
        using var first = RunSession();
        using var second = RunSession();

        Assert.SequenceEqual(first.Ticks, second.Ticks);
        Assert.SequenceEqual(first.Frames, second.Frames);
        Assert.SequenceEqual(first.Record().ToBytes(), second.Record().ToBytes());
    }

    [Case]
    public static void Random_sessions_lose_and_duplicate_no_edge_whatever_the_Frame_cadence()
    {
        var seed = CaseSeed.Use();
        var random = new SeededRandom(seed);

        // Alternate presses and releases of Space at least 25 ms apart, so each falls in a Fixed Update of its own.
        var script = new List<(int At, bool Down)>();
        var at = 5;
        var down = true;
        for (var i = 0; i < 40; i++)
        {
            script.Add((at, down));
            down = !down;
            at += 25 + random.NextInt(120);
        }

        var end = at + 200;
        var cadences = new List<int> { 20, 20 };
        for (var i = 0; i < 4; i++)
        {
            // At most five Fixed Updates fit a Frame (100 ms at 50 Hz); beyond that time is dropped and the events of a Frame are squeezed into the ticks it did run.
            cadences.Add(5 + random.NextInt(96));
        }

        List<Sample>? reference = null;
        foreach (var cadence in cadences)
        {
            using var rig = new Rig();
            rig.Step(0);
            foreach (var (when, isDown) in script)
            {
                if (isDown)
                {
                    rig.KeyDown(when, Keys.Space);
                }
                else
                {
                    rig.KeyUp(when, Keys.Space);
                }
            }

            rig.Step(cadence, end / cadence);
            rig.Step(20, 20);

            var presses = rig.Ticks.Count(s => s.Jump.Pressed);
            var releases = rig.Ticks.Count(s => s.Jump.Released);
            Assert.Equal(script.Count(s => s.Down), presses, $"presses at cadence {cadence} ms, seed {seed}");
            Assert.Equal(script.Count(s => !s.Down), releases, $"releases at cadence {cadence} ms, seed {seed}");

            var common = rig.Ticks.Take(Math.Min(rig.Ticks.Count, 150)).ToList();
            if (reference is null)
            {
                reference = common;
            }
            else
            {
                var shared = Math.Min(reference.Count, common.Count);
                Assert.SequenceEqual(reference.Take(shared), common.Take(shared), $"cadence {cadence} ms, seed {seed}");
            }
        }
    }
}

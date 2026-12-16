using System;
using System.Collections.Generic;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Particles.Cases;

/// <summary>
/// What the Game observes of an Emitter (ADR 0014): play state, emitter time, burst timing, per-Frame spawn counts and completion, all computed on the CPU from the Definition. They are compared with a naive
/// integer model that lists every spawn (<see cref="PlaybackModel"/>), and a few values worked out by hand. Time moves in units of 1/64 second so every comparison is exact.
/// </summary>
public static class PlaybackCases
{
    private const int Huge = 1 << 20;

    private static EmitterDefinition Define(int durationUnits, bool looping, int rate, IReadOnlyList<(int Unit, int Count)> bursts, int lifetimeMaxUnits, int maxParticles = Huge)
    {
        var list = new List<ParticleBurst>();
        foreach (var (unit, count) in bursts)
        {
            list.Add(new ParticleBurst(Units.SecondsF(unit), count));
        }

        return new EmitterDefinition
        {
            Duration = Units.SecondsF(durationUnits),
            Looping = looping,
            Rate = rate,
            Bursts = list,
            MaxParticles = maxParticles,
            Lifetime = new ParticleRange(Units.SecondsF(Math.Max(1, lifetimeMaxUnits / 2)), Units.SecondsF(lifetimeMaxUnits)),
        };
    }

    [Case]
    public static void Spawn_counts_per_Frame_match_the_reference_model_for_random_definitions_and_Frame_times()
    {
        var random = new SeededRandom(CaseSeed.Use());
        for (var trial = 0; trial < 400; trial++)
        {
            var durationUnits = 1 + random.NextInt(200);
            var looping = random.NextInt(2) == 0;
            var rate = random.NextInt(4) == 0 ? 0 : random.NextInt(60);
            var bursts = new List<(int, int)>();
            for (var b = random.NextInt(4); b > 0; b--)
            {
                bursts.Add((random.NextInt(durationUnits + 30), random.NextInt(20)));
            }

            var lifetimeUnits = 1 + random.NextInt(100);
            var model = new PlaybackModel(durationUnits, looping, rate, bursts, lifetimeUnits);
            var definition = Define(durationUnits, looping, rate, bursts, lifetimeUnits);
            var emitter = Emitter.Create(new EmitterHandle(1), 7);
            long units = 0;
            long spawned = 0;
            for (long frame = 1; frame <= 120; frame++)
            {
                // Frame 1 has no time before it; the others are 0 to 12 units apart, so zero-length Frames are in the mix.
                var step = frame == 1 ? 0 : random.NextInt(13);
                units += step;
                var wasCompleted = (emitter.Flags & EmitterFlags.Completed) != 0;
                var timeBefore = emitter.Time;
                EmitterPlayback.Advance(definition, ref emitter, Units.Seconds(step), frame);
                var expected = model.SpawnedBy(units);
                var context = $"trial {trial}, Frame {frame}, unit {units}, duration {durationUnits}, looping {looping}, rate {rate}";
                Assert.Equal((int)(expected - spawned), (int)emitter.SpawnCount, context + ": spawns this Frame");
                Assert.Equal(expected, emitter.Spawned, context + ": spawns so far");
                Assert.Equal((uint)(expected - emitter.SpawnCount), emitter.SpawnStart, context + ": the spawn indices run on from the last Frame");
                // A completed Emitter is done: its time stops where it completed.
                Assert.Equal(wasCompleted ? timeBefore : Units.Seconds(units), emitter.Time, context + ": emitter time");
                spawned = expected;
            }
        }
    }

    [Case]
    public static void A_rate_and_a_burst_spawn_on_the_Frames_worked_out_by_hand()
    {
        // 10 a second for one second, a burst of 5 at half a second, Frames a quarter second apart from t = 0 (Frame 1). The rate spawns are at 0, 0.1, ..., 0.9: by t = 0, 0.25, 0.5, 0.75, 1.0 that is 1, 3, 6, 8, 10;
        // the burst adds 5 from t = 0.5 on, so the totals are 1, 3, 11, 13, 15 and the Frames spawn 1, 2, 8, 2, 2, then nothing.
        var definition = new EmitterDefinition { Duration = 1, Rate = 10, Bursts = [new ParticleBurst(0.5f, 5)], Lifetime = ParticleRange.Of(0.5f), MaxParticles = 1000 };
        var emitter = Emitter.Create(new EmitterHandle(1), 1);
        var counts = new List<int>();
        for (var frame = 1; frame <= 8; frame++)
        {
            EmitterPlayback.Advance(definition, ref emitter, frame == 1 ? 0 : 0.25, frame);
            counts.Add((int)emitter.SpawnCount);
        }

        Assert.SequenceEqual(new[] { 1, 2, 8, 2, 2, 0, 0, 0 }, counts, "spawns per Frame");
        Assert.Equal(15L, emitter.Spawned);
    }

    [Case]
    public static void A_non_looping_Emitter_completes_on_the_Frame_its_duration_and_longest_lifetime_have_passed()
    {
        var random = new SeededRandom(CaseSeed.Use());
        for (var trial = 0; trial < 300; trial++)
        {
            var durationUnits = 1 + random.NextInt(100);
            var lifetimeUnits = 1 + random.NextInt(100);
            var model = new PlaybackModel(durationUnits, false, random.NextInt(30), [], lifetimeUnits);
            var definition = Define(durationUnits, false, model.RatePerSecond, [], lifetimeUnits);
            var emitter = Emitter.Create(new EmitterHandle(1), 3);
            long units = 0;
            long completedFrame = -1;
            for (long frame = 1; frame <= 400; frame++)
            {
                var step = frame == 1 ? 0 : 1 + random.NextInt(6);
                units += step;
                EmitterPlayback.Advance(definition, ref emitter, Units.Seconds(step), frame);
                var shouldBeComplete = units >= model.CompletionUnit();
                var context = $"trial {trial}, Frame {frame}, unit {units}, completes at unit {model.CompletionUnit()}";
                Assert.Equal(shouldBeComplete, (emitter.Flags & EmitterFlags.Completed) != 0, context + ": completed");
                if (shouldBeComplete && completedFrame < 0)
                {
                    completedFrame = frame;
                    Assert.Equal(frame, emitter.CompletedFrame, context + ": the Frame it completed in");
                }
            }

            Assert.True(completedFrame > 0, $"trial {trial}: the Emitter never completed");
        }
    }

    [Case]
    public static void A_completed_Emitter_spawns_nothing_and_keeps_its_completion_Frame()
    {
        var definition = new EmitterDefinition { Duration = 0.25f, Rate = 8, Lifetime = ParticleRange.Of(0.25f), MaxParticles = 100 };
        var emitter = Emitter.Create(new EmitterHandle(1), 1);
        long completed = -1;
        for (var frame = 1; frame <= 20; frame++)
        {
            EmitterPlayback.Advance(definition, ref emitter, frame == 1 ? 0 : 0.125, frame);
            if (completed < 0 && (emitter.Flags & EmitterFlags.Completed) != 0)
            {
                completed = frame;
            }
        }

        // Time 0.5 is the fourth step of 0.125 after Frame 1, so Frame 5.
        Assert.Equal(5L, completed);
        Assert.Equal(5L, emitter.CompletedFrame);
        Assert.Equal(0u, emitter.SpawnCount);
        Assert.Equal(2L, emitter.Spawned);
    }

    [Case]
    public static void A_looping_Emitter_never_completes_and_a_stopped_one_completes_a_longest_lifetime_after_the_stop()
    {
        var definition = new EmitterDefinition { Duration = 1, Looping = true, Rate = 4, Lifetime = new ParticleRange(0.25f, 0.5f), MaxParticles = 1000 };
        var emitter = Emitter.Create(new EmitterHandle(1), 1);
        for (var frame = 1; frame <= 40; frame++)
        {
            EmitterPlayback.Advance(definition, ref emitter, frame == 1 ? 0 : 0.25, frame);
            Assert.False((emitter.Flags & EmitterFlags.Completed) != 0, "a looping Emitter has not completed at Frame " + frame);
        }

        // 40 Frames: time 9.75, 4 spawns a second from t = 0 in cycles of 1 s: 4 * 9 + the spawns at 9.0 .. 9.75 (4) = 40.
        Assert.Equal(40L, emitter.Spawned);
        emitter.Stop();
        long completed = -1;
        for (var frame = 41; frame <= 60; frame++)
        {
            EmitterPlayback.Advance(definition, ref emitter, 0.25, frame);
            Assert.Equal(0u, emitter.SpawnCount, "a stopped Emitter spawns nothing, Frame " + frame);
            if (completed < 0 && (emitter.Flags & EmitterFlags.Completed) != 0)
            {
                completed = frame;
            }
        }

        // Stopped at time 9.75; the longest lifetime is 0.5, so it is complete at 10.25: the first Frame at or after is the one at 10.25, two Frames on (10.0, 10.25): Frame 42.
        Assert.Equal(42L, completed);
        Assert.Equal(40L, emitter.Spawned);
    }

    [Case]
    public static void A_paused_Emitter_holds_its_time_and_spawns_nothing_until_it_plays_again()
    {
        var definition = new EmitterDefinition { Duration = 1, Looping = true, Rate = 8, Lifetime = ParticleRange.Of(0.25f), MaxParticles = 1000 };
        var emitter = Emitter.Create(new EmitterHandle(1), 1);
        EmitterPlayback.Advance(definition, ref emitter, 0, 1);
        EmitterPlayback.Advance(definition, ref emitter, 0.25, 2);
        Assert.Equal(0.25, emitter.Time);
        Assert.Equal(3L, emitter.Spawned);
        emitter.Flags &= ~EmitterFlags.Playing;
        for (var frame = 3; frame <= 10; frame++)
        {
            EmitterPlayback.Advance(definition, ref emitter, 0.25, frame);
            Assert.Equal(0u, emitter.SpawnCount, "paused, Frame " + frame);
            Assert.Equal(0.25, emitter.Time, "paused time, Frame " + frame);
        }

        emitter.Flags |= EmitterFlags.Playing;
        EmitterPlayback.Advance(definition, ref emitter, 0.25, 11);
        Assert.Equal(0.5, emitter.Time);
        Assert.Equal(2u, emitter.SpawnCount);
    }

    [Case]
    public static void More_spawns_in_a_Frame_than_the_slice_holds_keep_the_newest_ones()
    {
        // A burst of 200 into a slice of 64: the ring holds the last 64, which are spawn indices 136 to 199.
        var definition = new EmitterDefinition { Duration = 1, Bursts = [new ParticleBurst(0, 200)], MaxParticles = 64 };
        var emitter = Emitter.Create(new EmitterHandle(1), 1);
        EmitterPlayback.Advance(definition, ref emitter, 0, 1);
        Assert.Equal(200L, emitter.Spawned);
        Assert.Equal(64u, emitter.SpawnCount);
        Assert.Equal(136u, emitter.SpawnStart);
    }
}

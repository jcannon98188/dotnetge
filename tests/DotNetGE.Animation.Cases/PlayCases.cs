using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using DotNetGE.Ecs;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Animation.Cases;

/// <summary>
/// Sprite Clips playing in a headless Game (ADR 0028): clips baked from authoring text, mounted and loaded by the Asset Service, played by the animation System one Frame at a time, with the Sprite each Frame shows
/// and the Animation Events each Frame raises checked against the Frames worked out by hand. A step is 1/64 second; a Frame k of steps of one is at step k - 1, because the first Frame has no time before it.
/// </summary>
public static class PlayCases
{
    private const string Run = "clips/run.spriteclip";
    private const string Other = "clips/other.spriteclip";

    private static readonly string[] Names = ["a", "b", "c", "d"];

    /// <summary>Four frames of 8 steps (0.125 s) each, a clip of 32 steps, with the markers given as (step, id).</summary>
    private static string ClipText(string direction, bool loop, params (int Step, int Id)[] markers)
    {
        var text = new StringBuilder();
        text.Append("{ \"direction\": \"").Append(direction).Append("\", \"loop\": ").Append(loop ? "true" : "false").Append(", \"frames\": [");
        for (var i = 0; i < Names.Length; i++)
        {
            text.Append(i == 0 ? " " : ", ").Append("{ \"sprite\": \"sprites/hero.atlas#").Append(Names[i]).Append("\", \"duration\": 0.125 }");
        }

        text.Append(" ], \"events\": [");
        for (var i = 0; i < markers.Length; i++)
        {
            text.Append(i == 0 ? " " : ", ").Append("{ \"time\": ").Append((markers[i].Step / 64.0).ToString("R", CultureInfo.InvariantCulture)).Append(", \"id\": ").Append(markers[i].Id.ToString(CultureInfo.InvariantCulture)).Append(" }");
        }

        text.Append(" ] }");
        return text.ToString();
    }

    private static AnimationRig RigOf(string direction, bool loop, params (int Step, int Id)[] markers)
    {
        var rig = new AnimationRig((Run, ClipText(direction, loop, markers)));
        rig.Load(Run);
        return rig;
    }

    private static void AssertShows(AnimationRig rig, Entity entity, int frameIndex, string context)
    {
        Assert.Equal(ClipCases.Sprite(Names[frameIndex]), rig.SpriteOf(entity).Image, context + ": the Sprite shows " + Names[frameIndex]);
    }

    private static void AssertRaised(IReadOnlyList<Raised> expected, List<Raised> actual, string context)
    {
        Assert.Equal(expected.Count, actual.Count, context + ": the number of events");
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].Frame, actual[i].Frame, context + ": the Frame of event " + i);
            Assert.Equal(expected[i].Id, actual[i].Id, context + ": the id of event " + i);
        }
    }

    private static Raised At(long frame, int id) => new(frame, id, default);

    [Case]
    public static void A_looping_clip_shows_each_frame_for_its_duration_and_raises_each_marker_on_the_Frame_it_is_crossed()
    {
        // Frame k is at step k - 1: the marker at step 16 (0.25 s) is reached in Frame 17, the one at step 32 (the end of the pass) in Frame 33, and so on pass after pass.
        using var rig = RigOf("forward", loop: true, (16, 7), (32, 9));
        var entity = rig.Spawn(Run);
        var events = new List<Raised>();
        for (var frame = 1; frame <= 70; frame++)
        {
            events.AddRange(rig.Run(1));
            AssertShows(rig, entity, Math.Min(3, (frame - 1) % 32 / 8), "Frame " + frame);
        }

        AssertRaised([At(17, 7), At(33, 9), At(49, 7), At(65, 9)], events, "forward loop");
        Assert.Equal(70L, rig.Frames);
    }

    [Case]
    public static void An_Animation_Event_names_its_Entity_clip_marker_and_Frame_and_is_gone_the_next_Frame()
    {
        using var rig = RigOf("forward", loop: true, (16, 7));
        var entity = rig.Spawn(Run);
        for (var frame = 1; frame <= 16; frame++)
        {
            Assert.Equal(0, rig.Step().Count, "Frame " + frame + " raises nothing");
        }

        var raised = rig.Step();
        Assert.Equal(1, raised.Count);
        Assert.Equal(entity, raised[0].Entity);
        Assert.Equal(AnimationRig.Ref(Run), raised[0].Clip);
        Assert.Equal(0.25f, raised[0].Time);
        Assert.Equal(7, raised[0].Id);
        Assert.Equal(17L, raised[0].Frame);
        Assert.Equal(0, rig.Step().Count, "the event is not there in the Frame after");
    }

    [Case]
    public static void A_reversed_clip_plays_its_frames_backwards_and_raises_the_end_marker_first()
    {
        // A reversed pass starts at the end of the clip, where the marker at step 32 is, and the clock reaches the one at step 16 half way down.
        using var rig = RigOf("reverse", loop: true, (16, 7), (32, 9));
        var entity = rig.Spawn(Run);
        var events = new List<Raised>();
        for (var frame = 1; frame <= 70; frame++)
        {
            events.AddRange(rig.Run(1));
            AssertShows(rig, entity, Math.Min(3, (32 - (frame - 1) % 32) / 8), "Frame " + frame);
        }

        AssertRaised([At(1, 9), At(17, 7), At(33, 9), At(49, 7), At(65, 9)], events, "reverse loop");
    }

    [Case]
    public static void A_ping_pong_clip_plays_forward_then_back_and_a_marker_in_the_middle_fires_going_each_way()
    {
        // Steps 0 to 32 go forward and 32 to 64 come back: the marker at step 16 is reached at steps 16 and 48 of each round trip of 64, the one at the turn (step 32) only once.
        using var rig = RigOf("pingpong", loop: true, (16, 7), (32, 9));
        var entity = rig.Spawn(Run);
        var events = new List<Raised>();
        for (var frame = 1; frame <= 100; frame++)
        {
            events.AddRange(rig.Run(1));
            var step = (frame - 1) % 64;
            var position = step <= 32 ? step : 64 - step;
            AssertShows(rig, entity, Math.Min(3, position / 8), "Frame " + frame);
        }

        AssertRaised([At(17, 7), At(33, 9), At(49, 7), At(81, 7), At(97, 9)], events, "ping-pong");
    }

    [Case]
    public static void A_clip_that_does_not_loop_holds_its_last_frame_raises_its_markers_once_and_is_marked_finished()
    {
        using var rig = RigOf("forward", loop: false, (0, 5), (16, 7), (32, 9));
        var entity = rig.Spawn(Run);
        var events = new List<Raised>();
        for (var frame = 1; frame <= 80; frame++)
        {
            events.AddRange(rig.Run(1));
            AssertShows(rig, entity, Math.Min(3, (frame - 1) / 8), "Frame " + frame);
            var flags = rig.AnimatorOf(entity).Flags;
            if (frame < 33)
            {
                Assert.True((flags & SpriteAnimatorFlags.Playing) != 0 && (flags & SpriteAnimatorFlags.Finished) == 0, "Frame " + frame + " is still playing");
            }
            else
            {
                Assert.True((flags & SpriteAnimatorFlags.Playing) == 0 && (flags & SpriteAnimatorFlags.Finished) != 0, "Frame " + frame + " has finished");
            }
        }

        // The marker at the very start is raised in the first Frame, and the one at the end in the Frame the clock gets there.
        AssertRaised([At(1, 5), At(17, 7), At(33, 9)], events, "no loop");
    }

    [Case]
    public static void A_faster_animator_covers_more_of_the_clip_each_Frame_and_a_stopped_one_stays_where_it_is()
    {
        using var rig = RigOf("forward", loop: true, (16, 7), (32, 9));
        var fast = rig.Spawn(Run, speed: 2f);
        var still = rig.Spawn(Run, speed: 0f);
        var events = new List<Raised>();
        for (var frame = 1; frame <= 40; frame++)
        {
            foreach (var e in rig.Run(1))
            {
                Assert.Equal(fast, e.Entity, "only the animator that moves raises events");
                events.Add(e);
            }

            AssertShows(rig, fast, Math.Min(3, 2 * (frame - 1) % 32 / 8), "Frame " + frame);
            AssertShows(rig, still, 0, "Frame " + frame + " of the stopped animator");
        }

        AssertRaised([At(9, 7), At(17, 9), At(25, 7), At(33, 9)], events, "speed 2");
        Assert.Equal(0.0, rig.AnimatorOf(still).Elapsed);
    }

    [Case]
    public static void A_Frame_that_covers_several_markers_raises_them_in_the_order_the_clock_reaches_them()
    {
        // 40 steps a Frame: Frame 2 covers steps 1 to 40 (markers at 16 and 32), Frame 3 steps 41 to 80 (48, 64 and 80). A marker listed first is raised first only when the clock gets to it first.
        using var rig = RigOf("forward", loop: true, (32, 9), (16, 7));
        rig.Spawn(Run, speed: 40f);
        var events = rig.Run(3);
        AssertRaised([At(2, 7), At(2, 9), At(3, 7), At(3, 9), At(3, 7)], events, "40 steps a Frame");
    }

    [Case]
    public static void Markers_that_share_a_time_are_raised_in_the_order_the_clip_lists_them()
    {
        using var rig = RigOf("forward", loop: true, (16, 3), (16, 1), (16, 2));
        rig.Spawn(Run);
        AssertRaised([At(17, 3), At(17, 1), At(17, 2)], rig.Run(20), "three markers at one time");
    }

    [Case]
    public static void A_paused_animator_holds_its_frame_and_carries_on_from_there_when_it_plays_again()
    {
        using var rig = RigOf("forward", loop: true, (16, 7));
        var entity = rig.Spawn(Run);
        Assert.Equal(0, rig.Run(10).Count);
        AssertShows(rig, entity, 1, "Frame 10");
        Assert.Equal(9.0 / 64, rig.AnimatorOf(entity).Elapsed);

        rig.AnimatorOf(entity).Flags &= ~SpriteAnimatorFlags.Playing;
        Assert.Equal(0, rig.Run(20).Count);
        AssertShows(rig, entity, 1, "Frame 30, paused");
        Assert.Equal(9.0 / 64, rig.AnimatorOf(entity).Elapsed);

        // Frame 31 is the first with time again, 10 steps in; step 16 is Frame 37.
        rig.AnimatorOf(entity).Flags |= SpriteAnimatorFlags.Playing;
        var events = rig.Run(10);
        AssertRaised([At(37, 7)], events, "after resuming");
        AssertShows(rig, entity, 2, "Frame 40");
    }

    [Case]
    public static void Changing_the_clip_of_an_animator_starts_the_new_clip_from_its_beginning()
    {
        var rig = new AnimationRig(
            (Run, ClipText("forward", loop: true, (16, 7))),
            (Other, "{ \"frames\": [ { \"sprite\": \"sprites/hero.atlas#x\", \"duration\": 0.25 }, { \"sprite\": \"sprites/hero.atlas#y\", \"duration\": 0.25 } ], \"events\": [ { \"time\": 0, \"id\": 3 } ] }"));
        using (rig)
        {
            rig.Load(Run);
            rig.Load(Other);
            var entity = rig.Spawn(Run);
            Assert.Equal(0, rig.Run(10).Count);
            AssertShows(rig, entity, 1, "Frame 10");

            rig.AnimatorOf(entity).Clip = AnimationRig.Ref(Other);
            AssertRaised([At(11, 3)], rig.Run(1), "the first Frame of the new clip raises its marker at the start");
            Assert.Equal(ClipCases.Sprite("x"), rig.SpriteOf(entity).Image);

            // The new clip is two frames of 16 steps: y shows from step 16, which is Frame 11 + 15.
            rig.Run(14);
            Assert.Equal(ClipCases.Sprite("x"), rig.SpriteOf(entity).Image);
            rig.Run(1);
            Assert.Equal(ClipCases.Sprite("y"), rig.SpriteOf(entity).Image);
        }
    }

    [Case]
    public static void An_animator_whose_clip_is_not_loaded_waits_and_starts_when_the_clip_arrives()
    {
        using var rig = new AnimationRig((Run, ClipText("forward", loop: true, (16, 7))));
        var entity = rig.Spawn(Run);
        Assert.Equal(0, rig.Run(10).Count);
        Assert.True(rig.SpriteOf(entity).Image.IsNull, "no sprite is shown yet");
        Assert.Equal(0.0, rig.AnimatorOf(entity).Elapsed);
        Assert.True((rig.AnimatorOf(entity).Flags & SpriteAnimatorFlags.Started) == 0, "an animator that has not seen its clip has not started");

        // From Frame 11 the clip is there: that Frame is one step in, so step 16 is Frame 26.
        rig.Load(Run);
        var events = rig.Run(20);
        AssertRaised([At(26, 7)], events, "after the clip loaded");
        AssertShows(rig, entity, 2, "Frame 30");
    }

    [Case]
    public static void An_Entity_without_a_Sprite_still_animates_and_raises_events()
    {
        using var rig = RigOf("forward", loop: true, (16, 7));
        var entity = rig.Spawn(Run, withSprite: false);
        var events = rig.Run(20);
        AssertRaised([At(17, 7)], events, "no Sprite");
        Assert.Equal(2, rig.AnimatorOf(entity).Frame);
    }

    [Case]
    public static void Animators_on_the_same_clip_run_on_their_own_clocks_and_events_name_their_Entity()
    {
        using var rig = RigOf("forward", loop: true, (16, 7), (32, 9));
        var slow = rig.Spawn(Run);
        var fast = rig.Spawn(Run, speed: 2f);
        var events = rig.Run(17);
        var ofSlow = events.FindAll(e => e.Entity == slow);
        var ofFast = events.FindAll(e => e.Entity == fast);
        AssertRaised([At(17, 7)], ofSlow, "the animator at normal speed");
        AssertRaised([At(9, 7), At(17, 9)], ofFast, "the animator at double speed");
        Assert.Equal(events.Count, ofSlow.Count + ofFast.Count);
    }

    // The same Frames played by a reference that goes through every step of the clock one at a time: the Frames are of random lengths, so a Frame can cover several steps, markers and wraps.
    private static IEnumerable<int> PositionsAt(string direction, int step)
    {
        switch (direction)
        {
            case "forward":
                yield return step % 32;
                if (step > 0 && step % 32 == 0)
                {
                    yield return 32;
                }

                break;
            case "reverse":
                yield return 32 - step % 32;
                if (step > 0 && step % 32 == 0)
                {
                    yield return 0;
                }

                break;
            default:
                var round = step % 64;
                yield return round <= 32 ? round : 64 - round;
                break;
        }
    }

    private static void PlayRandomFrames(string direction)
    {
        var random = new SeededRandom(CaseSeed.Use());
        (int Step, int Id)[] markers = [(0, 10), (8, 11), (16, 12), (16, 13), (32, 14)];
        using var rig = RigOf(direction, loop: true, markers);
        var entity = rig.Spawn(Run);

        var frameEnds = new List<int>();
        var actual = new List<Raised>();
        var total = 0;
        for (var frame = 1; frame <= 80; frame++)
        {
            var steps = frame == 1 ? 1 : 1 + random.NextInt(45);
            total += frame == 1 ? 0 : steps;
            frameEnds.Add(total);
            actual.AddRange(rig.Frame(steps));
            var position = PositionsAt(direction, total).First();
            AssertShows(rig, entity, Math.Min(3, position / 8), $"{direction}: Frame {frame} at step {total}");
        }

        // The Frame a step belongs to is the first whose end is not before it; markers that are reached on the same step come in the order they are listed.
        var expected = new List<Raised>();
        for (var step = 0; step <= total; step++)
        {
            var frame = frameEnds.FindIndex(end => end >= step) + 1;
            var positions = PositionsAt(direction, step).ToArray();
            foreach (var (at, id) in markers)
            {
                if (Array.IndexOf(positions, at) >= 0)
                {
                    expected.Add(At(frame, id));
                }
            }
        }

        AssertRaised(expected, actual, $"{direction}: Frames of random lengths");
    }

    [Case]
    public static void Forward_play_over_Frames_of_random_lengths_raises_the_events_a_step_by_step_reference_does()
    {
        PlayRandomFrames("forward");
    }

    [Case]
    public static void Reverse_play_over_Frames_of_random_lengths_raises_the_events_a_step_by_step_reference_does()
    {
        PlayRandomFrames("reverse");
    }

    [Case]
    public static void Ping_pong_play_over_Frames_of_random_lengths_raises_the_events_a_step_by_step_reference_does()
    {
        PlayRandomFrames("pingpong");
    }
}

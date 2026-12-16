using System;
using System.Collections.Generic;
using System.Text;
using DotNetGE.Assets;
using DotNetGE.Graphics;
using DotNetGE.Sampling;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Animation.Cases;

/// <summary>The Sprite Clip Asset (ADR 0028): frame lookup, the baked bytes, the authoring text and the rules a clip must keep.</summary>
public static class ClipCases
{
    internal static AssetRef<SpriteAsset> Sprite(string name) => new(AssetId.FromPath("sprites/hero.atlas", name));

    private static SpriteClip RandomClip(ref SeededRandom random)
    {
        var frames = new List<SpriteClipFrame>();
        var count = 1 + random.NextInt(10);
        double total = 0;
        for (var i = 0; i < count; i++)
        {
            var duration = Draw.BetweenF(ref random, 0.01, 1);
            frames.Add(new SpriteClipFrame(Sprite("f" + random.NextInt(1000)), duration));
            total += duration;
        }

        var markers = new List<ClipMarker>();
        for (var i = random.NextInt(5); i > 0; i--)
        {
            markers.Add(new ClipMarker((float)(random.NextDouble() * total * 0.999), random.NextInt(100) - 50));
        }

        var direction = (PlaybackDirection)random.NextInt(3);
        return new SpriteClip(frames, direction, Draw.Chance(ref random, 0.5), markers);
    }

    [Case]
    public static void The_frame_showing_at_a_position_matches_a_scan_through_the_frames_for_random_clips()
    {
        var random = new SeededRandom(CaseSeed.Use());
        for (var trial = 0; trial < 300; trial++)
        {
            var clip = RandomClip(ref random);
            for (var i = 0; i < 40; i++)
            {
                var position = i < 5 ? clip.Duration * i / 4 : Draw.Between(ref random, -0.2, clip.Duration + 0.2);
                var expected = 0;
                double start = 0;
                for (var f = 0; f < clip.Frames.Count; f++)
                {
                    if (position >= start)
                    {
                        expected = f;
                    }

                    start += clip.Frames[f].Duration;
                }

                Assert.Equal(expected, clip.FrameAt(position), $"position {position} of a clip of {clip.Frames.Count} frames lasting {clip.Duration}");
            }
        }
    }

    [Case]
    public static void A_frame_covers_from_its_start_up_to_the_start_of_the_next_and_the_end_belongs_to_the_last()
    {
        var clip = new SpriteClip([new(Sprite("a"), 0.5f), new(Sprite("b"), 0.25f), new(Sprite("c"), 0.25f)]);
        Assert.Equal(1.0, clip.Duration);
        Assert.Equal(0, clip.FrameAt(0));
        Assert.Equal(0, clip.FrameAt(0.4999));
        Assert.Equal(1, clip.FrameAt(0.5));
        Assert.Equal(2, clip.FrameAt(0.75));
        Assert.Equal(2, clip.FrameAt(1));
        Assert.Equal(2, clip.FrameAt(5));
        Assert.Equal(0, clip.FrameAt(-5));
        Assert.Equal(0, clip.FrameAt(double.NaN));
    }

    [Case]
    public static void A_clip_survives_baking_and_decoding_for_random_clips()
    {
        var random = new SeededRandom(CaseSeed.Use());
        for (var trial = 0; trial < 200; trial++)
        {
            var clip = RandomClip(ref random);
            var decoded = SpriteClipFormat.Decode(SpriteClipFormat.Encode(clip));
            Assert.Equal(clip.Direction, decoded.Direction);
            Assert.Equal(clip.Loops, decoded.Loops);
            Assert.SequenceEqual(clip.Frames, decoded.Frames);
            Assert.SequenceEqual(clip.Markers, decoded.Markers);
            Assert.Equal(clip.Duration, decoded.Duration);
        }
    }

    [Case]
    public static void Bytes_that_are_not_a_baked_clip_are_refused_whatever_is_cut_off_or_changed()
    {
        var clip = new SpriteClip([new(Sprite("a"), 0.5f), new(Sprite("b"), 0.25f)], PlaybackDirection.PingPong, true, [new ClipMarker(0.1f, 7)]);
        var bytes = SpriteClipFormat.Encode(clip);
        Assert.Throws<SpriteClipException>(() => SpriteClipFormat.Decode(Array.Empty<byte>()));
        Assert.Throws<SpriteClipException>(() => SpriteClipFormat.Decode(Encoding.ASCII.GetBytes("not a clip at all, just text")));
        for (var length = 0; length < bytes.Length; length++)
        {
            var cut = bytes[..length];
            Assert.Throws<SpriteClipException>(() => SpriteClipFormat.Decode(cut));
        }

        // A frame count the bytes cannot hold, a duration that is not above zero, and a marker past the end of the clip.
        var tooMany = (byte[])bytes.Clone();
        BitConverter.TryWriteBytes(tooMany.AsSpan(10), 1000);
        Assert.Throws<SpriteClipException>(() => SpriteClipFormat.Decode(tooMany));
        var noDuration = (byte[])bytes.Clone();
        BitConverter.TryWriteBytes(noDuration.AsSpan(22), 0f);
        Assert.Throws<SpriteClipException>(() => SpriteClipFormat.Decode(noDuration));
        var pastEnd = (byte[])bytes.Clone();
        BitConverter.TryWriteBytes(pastEnd.AsSpan(bytes.Length - 8), 99f);
        Assert.Throws<SpriteClipException>(() => SpriteClipFormat.Decode(pastEnd));
        var badDirection = (byte[])bytes.Clone();
        badDirection[8] = 9;
        Assert.Throws<SpriteClipException>(() => SpriteClipFormat.Decode(badDirection));
    }

    [Case]
    public static void The_authoring_text_of_a_clip_bakes_to_the_clip_it_describes()
    {
        const string Text = """
            {
              // A run cycle.
              "direction": "pingpong",
              "loop": false,
              "frames": [
                { "sprite": "sprites/hero.atlas#run1", "duration": 0.125 },
                { "sprite": "sprites/hero.atlas#run2", "duration": 0.25 },
              ],
              "events": [ { "time": 0.125, "id": 5 }, { "time": 0.375, "id": -1 } ]
            }
            """;
        var clip = SpriteClipFormat.Decode(SpriteClipFormat.BakeText(Text));
        Assert.Equal(PlaybackDirection.PingPong, clip.Direction);
        Assert.False(clip.Loops);
        Assert.Equal(2, clip.Frames.Count);
        Assert.Equal(AssetId.FromPath("sprites/hero.atlas", "run1"), clip.Frames[0].Image.Id);
        Assert.Equal(0.125f, clip.Frames[0].Duration);
        Assert.Equal(AssetId.FromPath("sprites/hero.atlas", "run2"), clip.Frames[1].Image.Id);
        Assert.Equal(0.375, clip.Duration);
        Assert.SequenceEqual(new[] { new ClipMarker(0.125f, 5), new ClipMarker(0.375f, -1) }, clip.Markers);

        // Only the frames are required: a clip plays forward and loops unless it says otherwise.
        var plain = SpriteClipFormat.ParseText("""{ "frames": [ { "sprite": "a.png", "duration": 1 } ] }""");
        Assert.Equal(PlaybackDirection.Forward, plain.Direction);
        Assert.True(plain.Loops);
        Assert.Equal(AssetId.FromPath("a.png"), plain.Frames[0].Image.Id);
        Assert.Equal(0, plain.Markers.Count);
    }

    [Case]
    public static void Authoring_text_that_does_not_describe_a_clip_is_refused_with_a_message()
    {
        var bad = new[]
        {
            "",
            "[]",
            "{ not json",
            """{ "frames": [] }""",
            """{ "frames": 3 }""",
            """{ "frames": [ { "duration": 1 } ] }""",
            """{ "frames": [ { "sprite": "a.png" } ] }""",
            """{ "frames": [ { "sprite": "a.png", "duration": 0 } ] }""",
            """{ "frames": [ { "sprite": "a.png", "duration": -1 } ] }""",
            """{ "frames": [ { "sprite": "a.png", "duration": "fast" } ] }""",
            """{ "frames": [ { "sprite": "a.png", "duration": 1, "speed": 2 } ] }""",
            """{ "direction": "sideways", "frames": [ { "sprite": "a.png", "duration": 1 } ] }""",
            """{ "loop": "yes", "frames": [ { "sprite": "a.png", "duration": 1 } ] }""",
            """{ "frames": [ { "sprite": "a.png", "duration": 1 } ], "events": [ { "time": 2, "id": 1 } ] }""",
            """{ "frames": [ { "sprite": "a.png", "duration": 1 } ], "events": [ { "time": 0.5 } ] }""",
            """{ "frames": [ { "sprite": "a.png", "duration": 1 } ], "events": [ { "time": 0.5, "id": 1.5 } ] }""",
            """{ "frames": [ { "sprite": "a.png", "duration": 1 } ], "tempo": 3 }""",
        };
        foreach (var text in bad)
        {
            var failure = Assert.Throws<SpriteClipException>(() => SpriteClipFormat.BakeText(text));
            Assert.True(failure.Message.Length > 0, "the failure says what is wrong");
        }
    }

    [Case]
    public static void A_clip_refuses_no_frames_a_frame_that_lasts_no_time_and_a_marker_outside_the_clip()
    {
        Assert.Throws<ArgumentException>(() => new SpriteClip([]));
        Assert.Throws<ArgumentException>(() => new SpriteClip([new SpriteClipFrame(Sprite("a"), 0f)]));
        Assert.Throws<ArgumentException>(() => new SpriteClip([new SpriteClipFrame(Sprite("a"), -1f)]));
        Assert.Throws<ArgumentException>(() => new SpriteClip([new SpriteClipFrame(Sprite("a"), float.NaN)]));
        Assert.Throws<ArgumentException>(() => new SpriteClip([new SpriteClipFrame(Sprite("a"), float.PositiveInfinity)]));
        Assert.Throws<ArgumentException>(() => new SpriteClip([new SpriteClipFrame(Sprite("a"), 1f)], markers: [new ClipMarker(-0.1f, 1)]));
        Assert.Throws<ArgumentException>(() => new SpriteClip([new SpriteClipFrame(Sprite("a"), 1f)], markers: [new ClipMarker(1.5f, 1)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpriteClip([new SpriteClipFrame(Sprite("a"), 1f)], (PlaybackDirection)5));

        // A marker at either end of the clip is inside it.
        var clip = new SpriteClip([new SpriteClipFrame(Sprite("a"), 1f)], markers: [new ClipMarker(0f, 1), new ClipMarker(1f, 2)]);
        Assert.Equal(2, clip.Markers.Count);
    }
}

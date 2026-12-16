using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using DotNetGE.Assets;
using DotNetGE.Graphics;
using DotNetGE.Sampling;

namespace DotNetGE.Animation;

/// <summary>The data of a baked Sprite Clip was damaged or describes an invalid clip.</summary>
[UnstableApi]
public sealed class SpriteClipException : Exception
{
    /// <summary>Creates the exception.</summary>
    public SpriteClipException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// The baked form of a <see cref="SpriteClip"/> (ADR 0028 leaves the byte layout to the implementation), the Asset kind it is stored under, and the authoring text a build turns into it. The bytes are the
/// magic <c>DNGECLP1</c>, the direction (u8), the loop flag (u8), the frame count (i32), then per frame the sprite's Asset Id (u64) and duration (f32), the marker count (i32) and per marker its time (f32) and
/// id (i32), all little-endian.
/// </summary>
[UnstableApi]
public static class SpriteClipFormat
{
    /// <summary>The Asset kind a baked Sprite Clip is stored under, which <see cref="SpriteClipLoader"/> handles.</summary>
    public const string Kind = "sprite-clip";

    private static ReadOnlySpan<byte> Magic => "DNGECLP1"u8;

    /// <summary>The baked bytes of <paramref name="clip"/>.</summary>
    public static byte[] Encode(SpriteClip clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(Magic);
            writer.Write((byte)clip.Direction);
            writer.Write(clip.Loops ? (byte)1 : (byte)0);
            writer.Write(clip.Frames.Count);
            foreach (var frame in clip.Frames)
            {
                writer.Write(frame.Image.Id.Value);
                writer.Write(frame.Duration);
            }

            writer.Write(clip.Markers.Count);
            foreach (var marker in clip.Markers)
            {
                writer.Write(marker.Time);
                writer.Write(marker.Id);
            }
        }

        return stream.ToArray();
    }

    /// <summary>Reads a clip from baked bytes.</summary>
    /// <exception cref="SpriteClipException">The bytes are not a baked Sprite Clip, or describe an invalid one.</exception>
    public static SpriteClip Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < 18 || !data[..8].SequenceEqual(Magic))
        {
            throw new SpriteClipException("The bytes are not a baked Sprite Clip.");
        }

        try
        {
            var direction = (PlaybackDirection)data[8];
            var loops = data[9] != 0;
            var frameCount = BinaryPrimitives.ReadInt32LittleEndian(data[10..]);
            var at = 14;
            if (frameCount < 1 || frameCount > (data.Length - at) / 12)
            {
                throw new SpriteClipException("The baked Sprite Clip has no frames or a frame count its bytes cannot hold.");
            }

            var frames = new List<SpriteClipFrame>(frameCount);
            for (var i = 0; i < frameCount; i++)
            {
                var id = new AssetId(BinaryPrimitives.ReadUInt64LittleEndian(data[at..]));
                var duration = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(data[(at + 8)..]));
                at += 12;
                frames.Add(new SpriteClipFrame(new AssetRef<SpriteAsset>(id), duration));
            }

            var markerCount = BinaryPrimitives.ReadInt32LittleEndian(data[at..]);
            at += 4;
            if (markerCount < 0 || markerCount > (data.Length - at) / 8)
            {
                throw new SpriteClipException("The baked Sprite Clip has a marker count its bytes cannot hold.");
            }

            var markers = new List<ClipMarker>(markerCount);
            for (var i = 0; i < markerCount; i++)
            {
                var time = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(data[at..]));
                var id = BinaryPrimitives.ReadInt32LittleEndian(data[(at + 4)..]);
                at += 8;
                markers.Add(new ClipMarker(time, id));
            }

            return new SpriteClip(frames, direction, loops, markers);
        }
        catch (Exception e) when (e is ArgumentException or ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            throw new SpriteClipException("The baked Sprite Clip is invalid: " + e.Message);
        }
    }

    /// <summary>
    /// Turns the authoring text of a clip into its baked bytes. The text is JSON: <c>{"direction": "forward" | "reverse" | "pingpong", "loop": true, "frames": [{"sprite": "sprites/hero.atlas#run1", "duration": 0.1}, ...],
    /// "events": [{"time": 0.2, "id": 3}, ...]}</c>. A sprite is the path of its atlas and, after <c>#</c>, the name of the frame (the Sub-asset fragment). <c>direction</c> defaults to forward, <c>loop</c> to true and
    /// <c>events</c> to none. Reports the first problem as a <see cref="SpriteClipException"/>.
    /// </summary>
    /// <exception cref="SpriteClipException">The text is not valid JSON of that shape, or names an invalid clip.</exception>
    public static byte[] BakeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Encode(ParseText(text));
    }

    /// <summary>Reads the authoring text of a clip (see <see cref="BakeText"/>).</summary>
    /// <exception cref="SpriteClipException">The text is not valid JSON of that shape, or names an invalid clip.</exception>
    public static SpriteClip ParseText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            using var document = JsonDocument.Parse(text, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new SpriteClipException("A Sprite Clip is a JSON object.");
            }

            var direction = PlaybackDirection.Forward;
            var loops = true;
            var frames = new List<SpriteClipFrame>();
            var markers = new List<ClipMarker>();
            foreach (var property in root.EnumerateObject())
            {
                switch (property.Name)
                {
                    case "direction":
                        direction = ParseDirection(property.Value);
                        break;
                    case "loop":
                        if (property.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        {
                            throw new SpriteClipException("'loop' is true or false.");
                        }

                        loops = property.Value.GetBoolean();
                        break;
                    case "frames":
                        foreach (var frame in Items(property.Value, "frames"))
                        {
                            frames.Add(ParseFrame(frame, frames.Count));
                        }

                        break;
                    case "events":
                        foreach (var marker in Items(property.Value, "events"))
                        {
                            markers.Add(ParseMarker(marker, markers.Count));
                        }

                        break;
                    default:
                        throw new SpriteClipException($"Unknown property '{property.Name}'.");
                }
            }

            return new SpriteClip(frames, direction, loops, markers);
        }
        catch (JsonException e)
        {
            throw new SpriteClipException("The Sprite Clip text is not valid JSON: " + e.Message);
        }
        catch (ArgumentException e)
        {
            throw new SpriteClipException("The Sprite Clip is invalid: " + e.Message);
        }
    }

    private static List<JsonElement> Items(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Array)
        {
            throw new SpriteClipException($"'{name}' is a list.");
        }

        return [.. element.EnumerateArray()];
    }

    private static PlaybackDirection ParseDirection(JsonElement element)
    {
        var name = element.ValueKind == JsonValueKind.String ? element.GetString() : null;
        return name?.ToLowerInvariant() switch
        {
            "forward" => PlaybackDirection.Forward,
            "reverse" => PlaybackDirection.Reverse,
            "pingpong" or "ping-pong" => PlaybackDirection.PingPong,
            _ => throw new SpriteClipException("'direction' is \"forward\", \"reverse\" or \"pingpong\"."),
        };
    }

    private static SpriteClipFrame ParseFrame(JsonElement element, int index)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new SpriteClipException($"Frame {index} is an object with a sprite and a duration.");
        }

        string? sprite = null;
        float? duration = null;
        foreach (var property in element.EnumerateObject())
        {
            switch (property.Name)
            {
                case "sprite":
                    sprite = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : null;
                    break;
                case "duration":
                    duration = Number(property.Value, $"Frame {index} duration");
                    break;
                default:
                    throw new SpriteClipException($"Frame {index} has an unknown property '{property.Name}'.");
            }
        }

        if (string.IsNullOrEmpty(sprite))
        {
            throw new SpriteClipException($"Frame {index} names no sprite.");
        }

        if (duration is null)
        {
            throw new SpriteClipException($"Frame {index} has no duration.");
        }

        var hash = sprite.IndexOf('#', StringComparison.Ordinal);
        var id = hash < 0 ? AssetId.FromPath(sprite) : AssetId.FromPath(sprite[..hash], sprite[(hash + 1)..]);
        return new SpriteClipFrame(new AssetRef<SpriteAsset>(id), duration.Value);
    }

    private static ClipMarker ParseMarker(JsonElement element, int index)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new SpriteClipException($"Event {index} is an object with a time and an id.");
        }

        float? time = null;
        int? id = null;
        foreach (var property in element.EnumerateObject())
        {
            switch (property.Name)
            {
                case "time":
                    time = Number(property.Value, $"Event {index} time");
                    break;
                case "id":
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out var value))
                    {
                        throw new SpriteClipException($"Event {index} id is a whole number.");
                    }

                    id = value;
                    break;
                default:
                    throw new SpriteClipException($"Event {index} has an unknown property '{property.Name}'.");
            }
        }

        if (time is null || id is null)
        {
            throw new SpriteClipException($"Event {index} needs a time and an id.");
        }

        return new ClipMarker(time.Value, id.Value);
    }

    private static float Number(JsonElement element, string what)
    {
        if (element.ValueKind != JsonValueKind.Number)
        {
            throw new SpriteClipException(what + " is a number.");
        }

        return float.Parse(element.GetRawText(), CultureInfo.InvariantCulture);
    }
}

/// <summary>The runtime half of the Sprite Clip Asset kind (ADR 0017): register it with <see cref="AssetService.RegisterLoader{T}"/> and a clip loads like any Asset. A clip needs nothing else loaded; the sprites it names load on their own.</summary>
[UnstableApi]
public sealed class SpriteClipLoader : AssetLoader<SpriteClip>
{
    /// <inheritdoc />
    public override string Kind => SpriteClipFormat.Kind;

    /// <inheritdoc />
    public override SpriteClip Decode(AssetDecodeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return SpriteClipFormat.Decode(context.Data);
    }
}

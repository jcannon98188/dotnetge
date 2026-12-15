using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using DotNetGE.Hosting;
using DotNetGE.Platform.Browser;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Platform.Browser.Cases;

/// <summary>
/// The wire format of the browser Platform Layer (ADR 0021) seen from outside: what the codecs produce and accept. The golden vectors in
/// <c>wire-vectors.json</c> are hand-computed and shared with the JS side, so a layout change has to be made in both halves.
/// </summary>
public static class WireCases
{
    [Case]
    public static void Every_golden_input_vector_decodes_to_the_expected_batch_and_encodes_back_to_the_same_bytes()
    {
        foreach (var vector in Vectors.Of("input"))
        {
            var bytes = vector.Bytes;
            Assert.True(InputMessageCodec.TryDecode(bytes, out var events, out var text, out var data), vector.Name + ": decodes");

            var expect = vector.Expect;
            var expectedEvents = expect.GetProperty("events");
            Assert.Equal(expectedEvents.GetArrayLength(), events.Length, vector.Name + ": event count");
            for (var i = 0; i < events.Length; i++)
            {
                var e = expectedEvents[i];
                Assert.Equal(e.GetProperty("kind").GetInt32(), (int)events[i].Kind, vector.Name + ": kind " + i);
                Assert.Equal(e.GetProperty("ticks").GetInt64(), events[i].TimestampTicks, vector.Name + ": ticks " + i);
                Assert.Equal(e.GetProperty("a").GetInt32(), events[i].A, vector.Name + ": a " + i);
                Assert.Equal(e.GetProperty("b").GetInt32(), events[i].B, vector.Name + ": b " + i);
                Assert.Equal(e.GetProperty("c").GetInt32(), events[i].C, vector.Name + ": c " + i);
                Assert.Equal(e.GetProperty("d").GetInt32(), events[i].D, vector.Name + ": d " + i);
            }

            Assert.Equal(expect.GetProperty("text").GetString(), new string(text), vector.Name + ": text");
            Assert.SequenceEqual(Vectors.Bytes(expect.GetProperty("data")), data, vector.Name + ": data");

            Assert.SequenceEqual(bytes, InputMessageCodec.Encode(events, text, data), vector.Name + ": re-encodes to the golden bytes");
        }
    }

    [Case]
    public static void Every_golden_lifecycle_vector_decodes_and_encodes_back_to_the_same_bytes()
    {
        foreach (var vector in Vectors.Of("lifecycle"))
        {
            Assert.True(ShimMessageCodec.TryDecode(vector.Bytes, out var message), vector.Name + ": decodes");
            var expect = vector.Expect;
            byte[] again;
            switch (expect.GetProperty("type").GetString())
            {
                case "surface":
                    Assert.Equal(ShimMessageKind.Surface, message.Kind, vector.Name);
                    Assert.Equal(expect.GetProperty("width").GetInt32(), message.Width, vector.Name);
                    Assert.Equal(expect.GetProperty("height").GetInt32(), message.Height, vector.Name);
                    Assert.Equal(expect.GetProperty("scale").GetSingle(), message.Scale, vector.Name);
                    again = ShimMessageCodec.EncodeSurface(message.Width, message.Height, message.Scale);
                    break;
                case "suspend":
                    Assert.Equal(ShimMessageKind.Suspend, message.Kind, vector.Name);
                    again = ShimMessageCodec.EncodeSuspend();
                    break;
                case "resume":
                    Assert.Equal(ShimMessageKind.Resume, message.Kind, vector.Name);
                    again = ShimMessageCodec.EncodeResume();
                    break;
                default:
                    throw new InvalidOperationException("Unknown lifecycle vector type in " + vector.Name);
            }

            Assert.SequenceEqual(vector.Bytes, again, vector.Name + ": re-encodes to the golden bytes");
        }
    }

    [Case]
    public static void Every_golden_command_vector_decodes_to_the_expected_commands_and_encodes_back_to_the_same_bytes()
    {
        foreach (var vector in Vectors.Of("commands"))
        {
            var decoded = new List<PlatformCommand>();
            Assert.True(PlatformCommandCodec.TryDecode(vector.Bytes, decoded), vector.Name + ": decodes");

            var expected = vector.Expect.GetProperty("commands");
            Assert.Equal(expected.GetArrayLength(), decoded.Count, vector.Name + ": command count");
            for (var i = 0; i < decoded.Count; i++)
            {
                var e = expected[i];
                var kind = e.GetProperty("kind").GetString();
                Assert.Equal(kind, decoded[i].Kind.ToString(), vector.Name + ": kind " + i);
                switch (decoded[i].Kind)
                {
                    case PlatformCommandKind.SetWindowTitle:
                        Assert.Equal(e.GetProperty("text").GetString(), decoded[i].Text, vector.Name);
                        break;
                    case PlatformCommandKind.StorageWrite:
                        Assert.Equal(e.GetProperty("id").GetInt32(), decoded[i].Id, vector.Name);
                        Assert.Equal(e.GetProperty("area").GetInt32(), (int)decoded[i].Area, vector.Name);
                        Assert.Equal(e.GetProperty("name").GetString(), decoded[i].Text, vector.Name);
                        Assert.SequenceEqual(Vectors.Bytes(e.GetProperty("data")), decoded[i].Data.ToArray(), vector.Name);
                        break;
                    case PlatformCommandKind.StorageRead:
                        Assert.Equal(e.GetProperty("id").GetInt32(), decoded[i].Id, vector.Name);
                        Assert.Equal(e.GetProperty("area").GetInt32(), (int)decoded[i].Area, vector.Name);
                        Assert.Equal(e.GetProperty("name").GetString(), decoded[i].Text, vector.Name);
                        break;
                }
            }

            Assert.SequenceEqual(vector.Bytes, PlatformCommandCodec.Encode(decoded), vector.Name + ": re-encodes to the golden bytes");
        }
    }

    [Case]
    public static void Odd_length_text_and_data_are_padded_to_four_bytes_and_survive_a_round_trip()
    {
        InputEvent[] events =
        [
            new(InputEventKind.Text, TimeSpan.FromTicks(5), 0, 3),
            new(InputEventKind.StorageReadCompleted, TimeSpan.FromTicks(6), 1, 0, 0, 5),
        ];
        var bytes = InputMessageCodec.Encode(events, "abc", [1, 2, 3, 4, 5]);

        Assert.Equal(0, bytes.Length % 4, "the message length is a whole number of words");
        Assert.True(InputMessageCodec.TryDecode(bytes, out var back, out var text, out var data), "decodes");
        Assert.Equal(2, back.Length);
        Assert.Equal("abc", new string(text));
        Assert.SequenceEqual(new byte[] { 1, 2, 3, 4, 5 }, data);
        Assert.Equal(6L, back[1].TimestampTicks);
    }

    [Case]
    public static void Every_truncation_of_a_valid_message_is_rejected_without_throwing()
    {
        var input = InputMessageCodec.Encode([new InputEvent(InputEventKind.Text, TimeSpan.FromTicks(1), 0, 2), new InputEvent(InputEventKind.PointerMove, TimeSpan.FromTicks(2), 10, 20)], "Hi", []);
        var commands = PlatformCommandCodec.Encode([new PlatformCommand(PlatformCommandKind.SetWindowTitle, "Title"), new PlatformCommand(PlatformCommandKind.StorageWrite, "blob", StorageArea.Cache, 3, new byte[] { 1, 2, 3 })]);
        var surface = ShimMessageCodec.EncodeSurface(640, 480, 1.5f);

        for (var length = 0; length < input.Length; length++)
        {
            Assert.False(InputMessageCodec.TryDecode(input.AsSpan(0, length), out _, out _, out _), "input truncated to " + length);
        }

        for (var length = 0; length < surface.Length; length++)
        {
            Assert.False(ShimMessageCodec.TryDecode(surface.AsSpan(0, length), out _), "surface truncated to " + length);
        }

        for (var length = 0; length < commands.Length; length++)
        {
            var into = new List<PlatformCommand>();
            var whole = PlatformCommandCodec.TryDecode(commands.AsSpan(0, length), into);

            // Cutting exactly between two records leaves a shorter, valid message: that is allowed, but a record is never half-read.
            Assert.True(whole || into.Count == 0, "a rejected command message leaves the list unchanged (cut at " + length + ")");
        }

        Assert.False(PlatformCommandCodec.TryDecode(commands.AsSpan(0, commands.Length - 1), new List<PlatformCommand>()), "a record cut short is rejected");
    }

    [Case]
    public static void A_message_on_the_wrong_channel_or_with_inconsistent_sizes_is_rejected()
    {
        var input = InputMessageCodec.Encode([new InputEvent(InputEventKind.KeyDown, TimeSpan.Zero, 4, 97)], [], []);

        var wrongChannel = (byte[])input.Clone();
        wrongChannel[0] = 2;
        Assert.False(InputMessageCodec.TryDecode(wrongChannel, out _, out _, out _), "an input decoder refuses another channel");

        var hugeCount = (byte[])input.Clone();
        hugeCount[4] = 0xff;
        hugeCount[5] = 0xff;
        hugeCount[6] = 0xff;
        hugeCount[7] = 0x7f;
        Assert.False(InputMessageCodec.TryDecode(hugeCount, out _, out _, out _), "an event count larger than the message");

        Assert.False(ShimMessageCodec.TryDecode(input, out _), "an input message is not a Shim message");
        Assert.False(PlatformCommandCodec.TryDecode(input, new List<PlatformCommand>()), "an input message is not a command message");

        var trailing = new byte[input.Length + 4];
        input.CopyTo(trailing, 0);
        Assert.False(InputMessageCodec.TryDecode(trailing, out _, out _, out _), "trailing bytes after the message");
    }

    [Case]
    public static void A_text_or_data_range_outside_its_arena_is_rejected_so_a_Game_never_slices_out_of_bounds()
    {
        var textOutside = InputMessageCodec.Encode([new InputEvent(InputEventKind.Text, TimeSpan.Zero, 1, 5)], "ab", []);
        Assert.False(InputMessageCodec.TryDecode(textOutside, out _, out _, out _), "a Text event beyond the text arena");

        var dataOutside = InputMessageCodec.Encode([new InputEvent(InputEventKind.StorageReadCompleted, TimeSpan.Zero, 1, 0, 2, 5)], [], [1, 2, 3]);
        Assert.False(InputMessageCodec.TryDecode(dataOutside, out _, out _, out _), "a read result beyond the data arena");

        var negative = InputMessageCodec.Encode([new InputEvent(InputEventKind.Text, TimeSpan.Zero, -1, 1)], "ab", []);
        Assert.False(InputMessageCodec.TryDecode(negative, out _, out _, out _), "a negative text offset");
    }

    [Case]
    public static void An_unknown_input_kind_passes_through_and_an_unknown_command_is_skipped_because_both_formats_are_append_only()
    {
        var unknownEvent = InputMessageCodec.Encode([new InputEvent((InputEventKind)999, TimeSpan.FromTicks(7), 1, 2, 3, 4)], [], []);
        Assert.True(InputMessageCodec.TryDecode(unknownEvent, out var events, out _, out _), "an unknown event kind decodes");
        Assert.Equal(999, (int)events[0].Kind);
        Assert.Equal(4, events[0].D);

        // Channel 3, an unknown opcode 99 with an 8-byte payload, then a Quit.
        byte[] bytes =
        [
            3, 0, 0, 0,
            99, 0, 0, 0, 8, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8,
            1, 0, 0, 0, 0, 0, 0, 0,
        ];
        var commands = new List<PlatformCommand>();
        Assert.True(PlatformCommandCodec.TryDecode(bytes, commands), "an unknown opcode is skipped by its length");
        Assert.Equal(1, commands.Count);
        Assert.Equal(PlatformCommandKind.Quit, commands[0].Kind);
    }

    [Case]
    public static void Random_bytes_never_throw_and_whatever_decodes_encodes_back_to_the_same_bytes()
    {
        var random = new Random(unchecked((int)CaseSeed.Use()));
        var accepted = 0;
        for (var round = 0; round < 3000; round++)
        {
            var bytes = new byte[random.Next(0, 80)];
            random.NextBytes(bytes);
            if (round % 2 == 0 && bytes.Length >= 4)
            {
                // Aim at the right channel so the body decoders are reached, not just the channel check.
                bytes[0] = (byte)(1 + (round / 2) % 3);
                bytes[1] = bytes[2] = bytes[3] = 0;
            }

            if (InputMessageCodec.TryDecode(bytes, out var events, out var text, out var data))
            {
                accepted++;
                Assert.SequenceEqual(bytes, InputMessageCodec.Encode(events, text, data), "input round trip of " + Convert.ToHexString(bytes));
            }

            if (ShimMessageCodec.TryDecode(bytes, out var message))
            {
                accepted++;
                Assert.Equal(Convert.ToHexString(bytes), Convert.ToHexString(Reencode(message)), "shim round trip");
            }

            var commands = new List<PlatformCommand>();
            if (PlatformCommandCodec.TryDecode(bytes, commands))
            {
                accepted++;
            }
            else
            {
                Assert.Equal(0, commands.Count, "a rejected command message leaves the list unchanged");
            }
        }

        Assert.True(accepted > 0, "the generator reaches the accepting paths");
    }

    [Case]
    public static void A_random_command_list_round_trips_exactly()
    {
        var random = new Random(unchecked((int)CaseSeed.Use()));
        for (var round = 0; round < 300; round++)
        {
            var commands = new List<PlatformCommand>();
            for (var i = random.Next(0, 6); i > 0; i--)
            {
                var name = new string((char)('a' + random.Next(0, 26)), random.Next(1, 9));
                var data = new byte[random.Next(0, 20)];
                random.NextBytes(data);
                commands.Add(random.Next(0, 4) switch
                {
                    0 => new PlatformCommand(PlatformCommandKind.Quit),
                    1 => new PlatformCommand(PlatformCommandKind.SetWindowTitle, name + "é世"),
                    2 => new PlatformCommand(PlatformCommandKind.StorageWrite, name, (StorageArea)random.Next(0, 2), random.Next(1, 1000), data),
                    _ => new PlatformCommand(PlatformCommandKind.StorageRead, name, (StorageArea)random.Next(0, 2), random.Next(1, 1000)),
                });
            }

            var bytes = PlatformCommandCodec.Encode(commands);
            var back = new List<PlatformCommand>();
            Assert.True(PlatformCommandCodec.TryDecode(bytes, back), "decodes");
            Assert.Equal(commands.Count, back.Count);
            for (var i = 0; i < commands.Count; i++)
            {
                Assert.Equal(commands[i].Kind, back[i].Kind);
                Assert.Equal(commands[i].Text, back[i].Text);
                Assert.Equal(commands[i].Id, back[i].Id);
                Assert.Equal(commands[i].Area, back[i].Area);
                Assert.SequenceEqual(commands[i].Data.ToArray(), back[i].Data.ToArray());
            }
        }
    }

    private static byte[] Reencode(ShimMessage message) => message.Kind switch
    {
        ShimMessageKind.Surface => ShimMessageCodec.EncodeSurface(message.Width, message.Height, message.Scale),
        ShimMessageKind.Suspend => ShimMessageCodec.EncodeSuspend(),
        _ => ShimMessageCodec.EncodeResume(),
    };

    /// <summary>One golden vector from <c>wire-vectors.json</c>.</summary>
    private sealed record Vector(string Name, byte[] Bytes, JsonElement Expect);

    private static class Vectors
    {
        private static List<(string Channel, Vector Vector)>? s_all;

        public static IEnumerable<Vector> Of(string channel)
        {
            s_all ??= Load();
            var found = false;
            foreach (var (c, vector) in s_all)
            {
                if (c == channel)
                {
                    found = true;
                    yield return vector;
                }
            }

            Assert.True(found, "no vectors for channel " + channel);
        }

        public static byte[] Bytes(JsonElement array)
        {
            var bytes = new byte[array.GetArrayLength()];
            for (var i = 0; i < bytes.Length; i++)
            {
                bytes[i] = (byte)array[i].GetInt32();
            }

            return bytes;
        }

        private static List<(string, Vector)> Load()
        {
            using var stream = typeof(WireCases).Assembly.GetManifestResourceStream("wire-vectors.json") ?? throw new InvalidOperationException("wire-vectors.json is not embedded.");
            using var reader = new StreamReader(stream);
            var document = JsonDocument.Parse(reader.ReadToEnd());
            var all = new List<(string, Vector)>();
            foreach (var item in document.RootElement.GetProperty("vectors").EnumerateArray())
            {
                var hex = item.GetProperty("hex").GetString()!.Replace(" ", string.Empty, StringComparison.Ordinal);
                var bytes = new byte[hex.Length / 2];
                for (var i = 0; i < bytes.Length; i++)
                {
                    bytes[i] = byte.Parse(hex.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                }

                all.Add((item.GetProperty("channel").GetString()!, new Vector(item.GetProperty("name").GetString()!, bytes, item.GetProperty("expect").Clone())));
            }

            return all;
        }
    }
}

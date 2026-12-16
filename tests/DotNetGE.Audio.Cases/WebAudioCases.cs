using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using DotNetGE.Audio.Browser;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Audio.Cases;

/// <summary>The wire vectors of <c>webaudio-wire.json</c>: the bytes, worked out by hand, that the C# and the JavaScript halves of the WebAudio Backend both have to agree on.</summary>
internal static class WireVectors
{
    private static JsonDocument? _document;

    public static JsonElement Root => (_document ??= Load()).RootElement;

    public static byte[] Bytes(string hex)
    {
        var digits = hex.Replace(" ", string.Empty, StringComparison.Ordinal);
        var bytes = new byte[digits.Length / 2];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = byte.Parse(digits.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }

        return bytes;
    }

    private static JsonDocument Load()
    {
        using var stream = typeof(WireVectors).Assembly.GetManifestResourceStream("webaudio-wire.json")
            ?? throw new InvalidOperationException("Missing embedded resource webaudio-wire.json");
        using var reader = new StreamReader(stream);
        return JsonDocument.Parse(reader.ReadToEnd());
    }
}

/// <summary>A stand-in for the engine on the page: it keeps what the Backend sends and answers with the completion records a Case gives it.</summary>
internal sealed class FakeWebAudioHost : IWebAudioHost
{
    private readonly Queue<byte[]> _answers = new();

    public int OpenedChannels { get; private set; } = -1;

    public int Opens { get; private set; }

    public int Disposals { get; private set; }

    public List<byte[]> Messages { get; } = [];

    public void Answer(AudioCompletion completion)
    {
        var record = new byte[WebAudioProtocol.CompletionSize];
        WebAudioProtocol.WriteCompletion(record, in completion);
        _answers.Enqueue(record);
    }

    public void Open(int channels)
    {
        Opens++;
        OpenedChannels = channels;
    }

    public void Send(ReadOnlySpan<byte> message) => Messages.Add(message.ToArray());

    public int Drain(Span<byte> destination)
    {
        var written = 0;
        while (_answers.Count > 0 && destination.Length - written >= WebAudioProtocol.CompletionSize)
        {
            _answers.Dequeue().CopyTo(destination[written..]);
            written += WebAudioProtocol.CompletionSize;
        }

        return written;
    }

    public void Dispose() => Disposals++;
}

/// <summary>
/// The wire format and the host-independent half of the WebAudio Backend (ADR 0025): what the Backend sends the engine on the page and what it makes of the
/// engine's answers. The bytes are compared with <c>webaudio-wire.json</c>, which the JavaScript half reads too. What the browser does with them is the
/// job of the Chromium suite (<c>tests/DotNetGE.Audio.Browser.Host.Wasm</c>).
/// </summary>
public static class WebAudioCases
{
    private static AudioCommand CommandOf(JsonElement e)
    {
        var command = new AudioCommand
        {
            Kind = (AudioCommandKind)e.GetProperty("kind").GetInt32(),
            Flags = (AudioCommandFlags)e.GetProperty("flags").GetInt32(),
            Voice = ulong.Parse(e.GetProperty("voice").GetString()!, CultureInfo.InvariantCulture),
            Clip = e.GetProperty("clip").GetInt32(),
            Ticks = e.GetProperty("ticks").GetInt64(),
            Pitch = (float)e.GetProperty("pitch").GetDouble(),
        };
        var gains = e.GetProperty("gains");
        for (var i = 0; i < gains.GetArrayLength(); i++)
        {
            command.Gains[i] = (float)gains[i].GetDouble();
        }

        return command;
    }

    [Case]
    public static void An_add_clip_message_is_the_header_and_the_samples_as_little_endian_16_bit()
    {
        var vector = WireVectors.Root.GetProperty("addClip");
        var samples = new List<short>();
        foreach (var s in vector.GetProperty("samples").EnumerateArray())
        {
            samples.Add((short)s.GetInt32());
        }

        var clip = new AudioClip([.. samples], vector.GetProperty("channels").GetInt32(), vector.GetProperty("rate").GetInt32());
        var buffer = new byte[WebAudioProtocol.AddClipSize(clip) + 3];

        var written = WebAudioProtocol.WriteAddClip(buffer, vector.GetProperty("clip").GetInt32(), clip);

        var expected = WireVectors.Bytes(vector.GetProperty("hex").GetString()!);
        Assert.Equal(expected.Length, written);
        Assert.SequenceEqual(expected, buffer[..written]);
    }

    [Case]
    public static void A_remove_clip_message_is_eight_bytes()
    {
        var vector = WireVectors.Root.GetProperty("removeClip");
        var buffer = new byte[WebAudioProtocol.RemoveClipSize];

        var written = WebAudioProtocol.WriteRemoveClip(buffer, vector.GetProperty("clip").GetInt32());

        Assert.Equal(WebAudioProtocol.RemoveClipSize, written);
        Assert.SequenceEqual(WireVectors.Bytes(vector.GetProperty("hex").GetString()!), buffer);
    }

    [Case]
    public static void A_command_batch_is_a_header_and_sixty_four_bytes_a_command_with_eight_gain_slots()
    {
        var vector = WireVectors.Root.GetProperty("commands");
        var commands = new List<AudioCommand>();
        foreach (var e in vector.GetProperty("commands").EnumerateArray())
        {
            commands.Add(CommandOf(e));
        }

        var buffer = new byte[WebAudioProtocol.CommandsSize(commands.Count)];
        var written = WebAudioProtocol.WriteCommands(buffer, [.. commands], vector.GetProperty("ticks").GetInt64());

        var expected = WireVectors.Bytes(vector.GetProperty("hex").GetString()!);
        Assert.Equal(WebAudioProtocol.CommandsSize(2), expected.Length);
        Assert.Equal(expected.Length, written);
        Assert.SequenceEqual(expected, buffer);
    }

    [Case]
    public static void A_completion_record_reads_back_what_the_engine_wrote_and_writes_the_same_bytes()
    {
        foreach (var vector in WireVectors.Root.GetProperty("completions").EnumerateArray())
        {
            var bytes = WireVectors.Bytes(vector.GetProperty("hex").GetString()!);
            Assert.Equal(WebAudioProtocol.CompletionSize, bytes.Length);

            Assert.True(WebAudioProtocol.TryReadCompletion(bytes, out var completion));

            Assert.Equal(vector.GetProperty("kind").GetInt32(), (int)completion.Kind);
            Assert.Equal(ulong.Parse(vector.GetProperty("voice").GetString()!, CultureInfo.InvariantCulture), completion.Voice);
            Assert.Equal(vector.GetProperty("frame").GetInt64(), completion.Frame);
            Assert.Equal(vector.GetProperty("value").GetInt32(), completion.Value);
            var again = new byte[WebAudioProtocol.CompletionSize];
            WebAudioProtocol.WriteCompletion(again, in completion);
            Assert.SequenceEqual(bytes, again);
        }
    }

    [Case]
    public static void A_short_completion_record_is_not_read()
    {
        var bytes = new byte[WebAudioProtocol.CompletionSize - 1];

        Assert.False(WebAudioProtocol.TryReadCompletion(bytes, out _));
    }

    [Case]
    public static void The_Backend_opens_a_fresh_engine_for_the_channels_of_its_layout()
    {
        foreach (var (layout, channels) in new[] { (AudioLayout.Mono, 1), (AudioLayout.Stereo, 2), (AudioLayout.Surround51, 6), (AudioLayout.Surround71, 8) })
        {
            var host = new FakeWebAudioHost();
            using var backend = new WebAudioBackend(host, layout);

            Assert.Equal(1, host.Opens);
            Assert.Equal(channels, host.OpenedChannels);
            Assert.Equal(layout, backend.Layout);
        }
    }

    [Case]
    public static void Clips_and_command_batches_reach_the_engine_as_the_messages_of_the_wire_format_in_order()
    {
        var host = new FakeWebAudioHost();
        using var backend = new WebAudioBackend(host);
        var clip = new AudioClip([1, 2, 3, 4], 2, 24000);
        var start = new AudioCommand { Kind = AudioCommandKind.StartVoice, Voice = 5, Clip = 3, Ticks = 480000, Pitch = 2f };
        start.Gains[0] = 0.5f;

        backend.AddClip(3, clip);
        backend.Submit([start], 400000);
        backend.RemoveClip(3);

        Assert.Equal(3, host.Messages.Count);
        var added = new byte[WebAudioProtocol.AddClipSize(clip)];
        WebAudioProtocol.WriteAddClip(added, 3, clip);
        Assert.SequenceEqual(added, host.Messages[0]);
        var batch = new byte[WebAudioProtocol.CommandsSize(1)];
        WebAudioProtocol.WriteCommands(batch, [start], 400000);
        Assert.SequenceEqual(batch, host.Messages[1]);
        var removed = new byte[WebAudioProtocol.RemoveClipSize];
        WebAudioProtocol.WriteRemoveClip(removed, 3);
        Assert.SequenceEqual(removed, host.Messages[2]);
    }

    [Case]
    public static void A_Frame_with_no_commands_sends_nothing_but_still_collects_the_engines_answers()
    {
        var host = new FakeWebAudioHost();
        using var backend = new WebAudioBackend(host);
        host.Answer(new AudioCompletion { Kind = AudioCompletionKind.VoiceFinished, Voice = 9, Frame = 777 });

        backend.Submit([], 0);

        Assert.Equal(0, host.Messages.Count);
        Assert.True(backend.Completions.TryDequeue(out var completion));
        Assert.Equal(AudioCompletionKind.VoiceFinished, completion.Kind);
        Assert.Equal(9UL, completion.Voice);
        Assert.Equal(777L, completion.Frame);
        Assert.False(backend.Completions.TryDequeue(out _));
    }

    [Case]
    public static void The_engines_answers_come_out_in_the_order_it_gave_them_however_many_there_are()
    {
        var host = new FakeWebAudioHost();
        using var backend = new WebAudioBackend(host);
        host.Answer(new AudioCompletion { Kind = AudioCompletionKind.LockChanged, Value = 1 });
        for (var i = 1; i <= 100; i++)
        {
            host.Answer(new AudioCompletion { Kind = AudioCompletionKind.VoiceFinished, Voice = (ulong)i, Frame = i * 10 });
        }

        host.Answer(new AudioCompletion { Kind = AudioCompletionKind.LockChanged, Value = 0, Frame = 5000 });
        backend.Poll();

        Assert.True(backend.Completions.TryDequeue(out var first));
        Assert.Equal(AudioCompletionKind.LockChanged, first.Kind);
        Assert.Equal(1, first.Value);
        for (var i = 1; i <= 100; i++)
        {
            Assert.True(backend.Completions.TryDequeue(out var finished));
            Assert.Equal((ulong)i, finished.Voice);
        }

        Assert.True(backend.Completions.TryDequeue(out var last));
        Assert.Equal(AudioCompletionKind.LockChanged, last.Kind);
        Assert.Equal(0, last.Value);
        Assert.Equal(5000L, last.Frame);
        Assert.False(backend.Completions.TryDequeue(out _));
    }

    [Case]
    public static void Disposing_the_Backend_releases_the_host_once_and_later_calls_are_refused()
    {
        var host = new FakeWebAudioHost();
        var backend = new WebAudioBackend(host);

        backend.Dispose();
        backend.Dispose();

        Assert.Equal(1, host.Disposals);
        Assert.Throws<ObjectDisposedException>(() => backend.Submit([], 0));
        Assert.Throws<ObjectDisposedException>(() => backend.AddClip(0, new AudioClip([0, 0], 1, 48000)));
        Assert.Throws<ObjectDisposedException>(() => backend.RemoveClip(0));
        Assert.Throws<ObjectDisposedException>(() => backend.Poll());
    }
}

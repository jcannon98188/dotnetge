using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Audio.Cases;

/// <summary>
/// The managed FLAC decoder (ADR 0025, ADR 0020). The Oracle is the recorded output of the reference decoder over each file in <c>tests/recordings/audio</c>; FLAC is
/// lossless, so the tolerance is exactly zero.
/// </summary>
public static class FlacCases
{
    private static void AssertMatchesRecording(string name, int channels, int rate)
    {
        var clip = FlacDecoder.Decode(RecordedAudio.Bytes(name + ".flac"));
        Assert.Equal(channels, clip.Channels);
        Assert.Equal(rate, clip.SampleRate);
        Assert.SequenceEqual(RecordedAudio.Pcm(name), clip.Samples.ToArray());
    }

    [Case]
    public static void A_mono_file_with_high_order_prediction_decodes_exactly_like_the_reference_decoder() =>
        AssertMatchesRecording("flac-mono-44100-level8", 1, 44100);

    [Case]
    public static void A_stereo_file_with_stereo_decorrelation_decodes_exactly_like_the_reference_decoder() =>
        AssertMatchesRecording("flac-stereo-48000-level5", 2, 48000);

    [Case]
    public static void A_stereo_file_with_fixed_predictors_decodes_exactly_like_the_reference_decoder() =>
        AssertMatchesRecording("flac-stereo-44100-level0", 2, 44100);

    [Case]
    public static void A_file_of_white_noise_stored_verbatim_decodes_exactly_like_the_reference_decoder() =>
        AssertMatchesRecording("flac-mono-22050-noise", 1, 22050);

    // The hand-built files below come from FlacWriter, a naive test-only encoder: the expected output is the source the file was written from.

    private static int[] Signal(int length, int seed, int amplitude = 20000)
    {
        var x = new int[length];
        var state = (uint)seed;
        for (var i = 0; i < length; i++)
        {
            state = (state * 1664525u) + 1013904223u;
            x[i] = (int)(Math.Sin(i * 0.05) * amplitude * 0.8) + (int)((state >> 20) % 400) - 200;
        }

        return x;
    }

    private static short[] Interleave(int[] left, int[]? right = null)
    {
        var channels = right is null ? 1 : 2;
        var samples = new short[left.Length * channels];
        for (var i = 0; i < left.Length; i++)
        {
            samples[i * channels] = (short)left[i];
            if (right is not null)
            {
                samples[(i * 2) + 1] = (short)right[i];
            }
        }

        return samples;
    }

    [Case]
    public static void Every_subframe_kind_a_mono_frame_can_hold_decodes_to_its_source()
    {
        FlacChannel[] kinds =
        [
            new(FlacKind.Verbatim), new(FlacKind.Fixed, 0), new(FlacKind.Fixed, 1), new(FlacKind.Fixed, 2), new(FlacKind.Fixed, 3), new(FlacKind.Fixed, 4),
            new(FlacKind.Lpc, 1), new(FlacKind.Lpc, 2), new(FlacKind.Lpc, 7), new(FlacKind.Fixed, 2, Escape: true), new(FlacKind.Lpc, 2, Escape: true),
        ];
        var writer = new FlacWriter(1, 44100, 16);
        var expected = new List<short>();
        for (var f = 0; f < kinds.Length; f++)
        {
            var block = Signal(300 + f, f + 1);
            writer.Frame([block], 0, [kinds[f]]);
            expected.AddRange(Interleave(block));
        }

        var constant = new int[257];
        Array.Fill(constant, -1234);
        writer.Frame([constant], 0, [new FlacChannel(FlacKind.Constant)]);
        expected.AddRange(Interleave(constant));

        var clip = FlacDecoder.Decode(writer.ToArray());

        Assert.Equal(1, clip.Channels);
        Assert.SequenceEqual(expected, clip.Samples.ToArray());
    }

    [Case]
    public static void Each_stereo_channel_assignment_restores_the_left_and_right_channels()
    {
        var writer = new FlacWriter(2, 48000, 16);
        var expected = new List<short>();
        foreach (var assignment in new[] { 1, 8, 9, 10 })
        {
            var left = Signal(512, 10 + assignment);
            var right = Signal(512, 20 + assignment, 9000);
            // An odd sample difference makes the mid channel lose its low bit, which only the side channel's low bit restores.
            right[3] = left[3] + 1;
            right[4] = left[4] - 7;
            var stored = assignment == 1 ? new[] { left, right } : FlacWriter.Decorrelate(left, right, assignment);
            writer.Frame(stored, assignment, [new FlacChannel(FlacKind.Fixed, 2), new FlacChannel(FlacKind.Lpc, 2)]);
            expected.AddRange(Interleave(left, right));
        }

        var clip = FlacDecoder.Decode(writer.ToArray());

        Assert.Equal(2, clip.Channels);
        Assert.Equal(48000, clip.SampleRate);
        Assert.SequenceEqual(expected, clip.Samples.ToArray());
    }

    [Case]
    public static void Frames_of_variable_and_explicitly_sized_blocks_decode_in_order()
    {
        var writer = new FlacWriter(1, 32000, 16);
        var expected = new List<short>();
        long position = 0;
        foreach (var length in new[] { 4096, 1000, 17, 70000 / 4, 192, 1 })
        {
            var block = Signal(length, length);
            writer.Frame([block], 0, [new FlacChannel(FlacKind.Fixed, 1)], variableBlockSize: true, number: position, explicitSize: length != 4096 && length != 192);
            expected.AddRange(Interleave(block));
            position += length;
        }

        var clip = FlacDecoder.Decode(writer.ToArray());

        Assert.SequenceEqual(expected, clip.Samples.ToArray());
    }

    [Case]
    public static void Samples_of_other_widths_reduce_to_16_bit_like_the_WAV_decoder_does()
    {
        // 8-bit signed samples shift up by 8: -128 -> -32768, 127 -> 32512.
        var eight = new FlacWriter(1, 8000, 8);
        eight.Frame([[-128, 127, 0, 1, -1, 64]], 0, [new FlacChannel(FlacKind.Verbatim)]);
        Assert.SequenceEqual(new short[] { -32768, 32512, 0, 256, -256, 16384 }, FlacDecoder.Decode(eight.ToArray()).Samples.ToArray());

        // 24-bit samples round to the nearest 16-bit value (half rounds up) and clamp: 0x7FFFFF -> 32767, 512 -> 2, -512 -> -2, 384 (1.5) -> 2, -384 (-1.5) -> -1, 127 -> 0.
        var wide = new FlacWriter(1, 96000, 24);
        wide.Frame([[0x7FFFFF, 512, -512, 384, -384, 127, -0x800000]], 0, [new FlacChannel(FlacKind.Verbatim)]);
        Assert.SequenceEqual(new short[] { 32767, 2, -2, 2, -1, 0, -32768 }, FlacDecoder.Decode(wide.ToArray()).Samples.ToArray());
    }

    [Case]
    public static void Wasted_low_bits_are_put_back()
    {
        var writer = new FlacWriter(1, 44100, 16);
        var block = new[] { 0, 8, -16, 24, 32760, -32768, 40, 48 };
        writer.Frame([block], 0, [new FlacChannel(FlacKind.Verbatim, WastedBits: 3)]);
        writer.Frame([block], 0, [new FlacChannel(FlacKind.Fixed, 1, WastedBits: 3)]);

        var samples = FlacDecoder.Decode(writer.ToArray()).Samples.ToArray();

        Assert.SequenceEqual(Interleave(block).Concat(Interleave(block)), samples);
    }

    [Case]
    public static void A_damaged_frame_a_missing_header_or_a_wide_file_fails_with_an_AudioDecodeException()
    {
        var writer = new FlacWriter(1, 44100, 16);
        writer.Frame([Signal(400, 1)], 0, [new FlacChannel(FlacKind.Fixed, 2)]);
        var good = writer.ToArray();
        Assert.Equal(400, FlacDecoder.Decode(good).FrameCount);

        var flippedPayload = (byte[])good.Clone();
        flippedPayload[^20] ^= 0x10;
        Assert.Throws<AudioDecodeException>(() => FlacDecoder.Decode(flippedPayload));

        var frameStart = Array.IndexOf(good, (byte)0xFF, 42);
        var damagedHeader = (byte[])good.Clone();
        damagedHeader[frameStart + 2] ^= 0x20;
        Assert.Throws<AudioDecodeException>(() => FlacDecoder.Decode(damagedHeader));

        Assert.Throws<AudioDecodeException>(() => FlacDecoder.Decode("RIFF....WAVE"u8));
        Assert.Throws<AudioDecodeException>(() => FlacDecoder.Decode("fLaC"u8));
        Assert.Throws<AudioDecodeException>(() => FlacDecoder.Decode(new FlacWriter(3, 44100, 16).ToArray()));
    }

    [Case]
    public static void A_last_frame_that_is_cut_off_is_dropped_and_the_earlier_ones_play()
    {
        var writer = new FlacWriter(1, 44100, 16);
        var first = Signal(300, 1);
        writer.Frame([first], 0, [new FlacChannel(FlacKind.Fixed, 2)]);
        var oneFrame = writer.ToArray().Length;
        writer.Frame([Signal(300, 2)], 0, [new FlacChannel(FlacKind.Fixed, 2)]);
        var both = writer.ToArray();

        var clip = FlacDecoder.Decode(both.AsSpan(0, both.Length - 30));

        Assert.SequenceEqual(Interleave(first), clip.Samples.ToArray());
        Assert.True(oneFrame < both.Length);
    }

    [Case]
    public static void A_FLAC_file_bakes_into_a_clip_and_a_Game_can_pack_it_as_it_is()
    {
        var flac = RecordedAudio.Bytes("flac-stereo-48000-level5.flac");
        var expected = RecordedAudio.Pcm("flac-stereo-48000-level5");

        var baked = AudioClipFormat.Decode(AudioClipFormat.FromFlac(flac));
        var packed = AudioClipFormat.Decode(flac);

        Assert.SequenceEqual(expected, baked.Samples.ToArray());
        Assert.SequenceEqual(expected, packed.Samples.ToArray());
        Assert.Equal(48000, packed.SampleRate);
        Assert.Equal(2, packed.Channels);
    }}

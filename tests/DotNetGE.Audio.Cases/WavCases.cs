using System;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Audio.Cases;

/// <summary>The managed WAV decoder and the baked Audio Clip (ADR 0025). Expected samples are worked out by hand from the file bytes, never by running the decoder's own arithmetic.</summary>
public static class WavCases
{
    [Case]
    public static void A_16_bit_PCM_file_decodes_bit_for_bit()
    {
        short[] samples = [0, 1, -1, 32767, -32768, 1234];
        var clip = WavDecoder.Decode(Sound.Wav(1, 1, 44100, 16, Sound.Pcm16(samples)));

        Assert.Equal(1, clip.Channels);
        Assert.Equal(44100, clip.SampleRate);
        Assert.Equal(6, clip.FrameCount);
        Assert.SequenceEqual(samples, clip.Samples.ToArray());
    }

    [Case]
    public static void A_stereo_file_keeps_its_interleaving_and_reports_its_duration()
    {
        short[] samples = [10, -10, 20, -20, 30, -30];
        var clip = WavDecoder.Decode(Sound.Wav(1, 2, 48000, 16, Sound.Pcm16(samples)));

        Assert.Equal(2, clip.Channels);
        Assert.Equal(3, clip.FrameCount);
        Assert.SequenceEqual(samples, clip.Samples.ToArray());
        Assert.Equal(TimeSpan.FromTicks(3 * TimeSpan.TicksPerSecond / 48000), clip.Duration);
    }

    [Case]
    public static void Other_integer_widths_reduce_to_16_bit_rounding_to_nearest()
    {
        // 8-bit is unsigned with 128 as silence: 128 -> 0, 255 -> 127 * 256, 0 -> -128 * 256.
        var eight = WavDecoder.Decode(Sound.Wav(1, 1, 48000, 8, [128, 255, 0]));
        Assert.SequenceEqual(new short[] { 0, 32512, -32768 }, eight.Samples.ToArray());

        // 24-bit little-endian: 0x7FFFFF clamps to 32767, 0x000200 (512) is exactly 2, 0xFFFE00 (-512) is exactly -2, and 0x000180 (384, i.e. 1.5) rounds up to 2.
        byte[] twentyFour = [0xFF, 0xFF, 0x7F, 0x00, 0x02, 0x00, 0x00, 0xFE, 0xFF, 0x80, 0x01, 0x00];
        var wide = WavDecoder.Decode(Sound.Wav(1, 1, 48000, 24, twentyFour));
        Assert.SequenceEqual(new short[] { 32767, 2, -2, 2 }, wide.Samples.ToArray());

        // 32-bit: 0x40000000 is half scale, 0x80000000 is full negative scale.
        byte[] thirtyTwo = [0x00, 0x00, 0x00, 0x40, 0x00, 0x00, 0x00, 0x80];
        var widest = WavDecoder.Decode(Sound.Wav(1, 1, 48000, 32, thirtyTwo));
        Assert.SequenceEqual(new short[] { 16384, -32768 }, widest.Samples.ToArray());
    }

    [Case]
    public static void Float_files_scale_to_16_bit_clamp_and_treat_NaN_as_silence()
    {
        var single = new byte[5 * 4];
        float[] values = [0.5f, -1f, 2f, float.NaN, -0.25f];
        for (var i = 0; i < values.Length; i++)
        {
            BitConverter.TryWriteBytes(single.AsSpan(i * 4), values[i]);
        }

        var clip = WavDecoder.Decode(Sound.Wav(3, 1, 48000, 32, single));
        Assert.SequenceEqual(new short[] { 16384, -32768, 32767, 0, -8192 }, clip.Samples.ToArray());

        var wide = new byte[8];
        BitConverter.TryWriteBytes(wide, 0.25);
        var doubles = WavDecoder.Decode(Sound.Wav(3, 1, 48000, 64, wide));
        Assert.SequenceEqual(new short[] { 8192 }, doubles.Samples.ToArray());
    }

    [Case]
    public static void The_extensible_header_and_chunks_before_the_data_are_read_through()
    {
        short[] samples = [5, -5, 7, -7];
        var file = Sound.Wav(1, 2, 48000, 16, Sound.Pcm16(samples), extensible: true, extraChunk: [1, 2, 3]);

        var clip = WavDecoder.Decode(file);

        Assert.Equal(2, clip.Channels);
        Assert.SequenceEqual(samples, clip.Samples.ToArray());
    }

    [Case]
    public static void A_data_size_that_runs_past_the_end_of_the_file_means_what_is_there()
    {
        var file = Sound.Wav(1, 1, 48000, 16, Sound.Pcm16(1, 2, 3, 4));
        // The data chunk size is the last four bytes of the 16-byte 'fmt ' chunk's successor: patch it to 0xFFFFFFFF as a streaming writer does.
        var sizeAt = file.AsSpan().IndexOf("data"u8) + 4;
        BitConverter.TryWriteBytes(file.AsSpan(sizeAt), uint.MaxValue);

        var clip = WavDecoder.Decode(file);

        Assert.SequenceEqual(new short[] { 1, 2, 3, 4 }, clip.Samples.ToArray());
    }

    [Case]
    public static void A_file_it_cannot_read_fails_with_an_AudioDecodeException()
    {
        Assert.Throws<AudioDecodeException>(() => WavDecoder.Decode("not a wav file at all"u8));
        Assert.Throws<AudioDecodeException>(() => WavDecoder.Decode(Sound.Wav(1, 6, 48000, 16, new byte[24])));
        Assert.Throws<AudioDecodeException>(() => WavDecoder.Decode(Sound.Wav(2, 1, 48000, 4, new byte[4])));
        Assert.Throws<AudioDecodeException>(() => WavDecoder.Decode(Sound.Wav(1, 1, 0, 16, new byte[4])));

        var noData = Sound.Wav(1, 1, 48000, 16, new byte[4]);
        Assert.Throws<AudioDecodeException>(() => WavDecoder.Decode(noData.AsSpan(0, noData.AsSpan().IndexOf("data"u8))));
    }

    [Case]
    public static void A_baked_clip_round_trips_and_a_plain_WAV_is_accepted_in_its_place()
    {
        short[] samples = [100, -200, 300, -400];
        var wav = Sound.Wav(1, 2, 32000, 16, Sound.Pcm16(samples));

        var baked = AudioClipFormat.FromWav(wav);
        var clip = AudioClipFormat.Decode(baked);
        var direct = AudioClipFormat.Decode(wav);

        Assert.Equal(2, clip.Channels);
        Assert.Equal(32000, clip.SampleRate);
        Assert.SequenceEqual(samples, clip.Samples.ToArray());
        Assert.SequenceEqual(samples, direct.Samples.ToArray());
        Assert.SequenceEqual(baked, AudioClipFormat.Encode(clip));
        Assert.Throws<AudioDecodeException>(() => AudioClipFormat.Decode(baked.AsSpan(0, baked.Length - 1)));
        Assert.Throws<AudioDecodeException>(() => AudioClipFormat.Decode(new byte[40]));
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Audio.Cases;

/// <summary>
/// The managed Vorbis decoder (ADR 0025, ADR 0020). The Oracle is the recorded output of the reference decoder (ffmpeg, pinned in <c>eng/oracles/manifest.json</c>) over
/// each Ogg file in <c>tests/recordings/audio</c>; Vorbis decoding floats through an inverse transform, so the 16-bit samples are compared within the named
/// <c>vorbis-pcm16-lsb</c> tolerance. The hand-built streams of <see cref="VorbisWriter"/> carry the structural paths whose expected output follows from the packet counts.
/// </summary>
public static class VorbisCases
{
    private static readonly double Tolerance = Tolerances.Of("vorbis-pcm16-lsb");

    // The recorded sources are half a second long (eng/oracles/audio/make-inputs.mjs), so the frames of a correct decode are known: the stream's last granule position says so.
    // The Oracle's own length differs at the very end (its demuxer trims in packet units), so the Case compares the frames both have and pins the length to the source.
    private static void AssertMatchesRecording(string name, int channels, int rate, int sourceFrames)
    {
        var clip = VorbisDecoder.Decode(RecordedAudio.Bytes(name + ".ogg"));
        var expected = RecordedAudio.Pcm(name);
        Assert.Equal(channels, clip.Channels);
        Assert.Equal(rate, clip.SampleRate);
        Assert.Equal(sourceFrames, clip.FrameCount);
        var common = Math.Min(expected.Length, clip.Samples.Length);
        Assert.True(common >= sourceFrames * channels - (1024 * channels), "the Oracle's output should be at most a block shorter than the source");
        AssertWithinTolerance(expected.AsSpan(0, common), clip.Samples[..common]);
    }

    private static void AssertWithinTolerance(ReadOnlySpan<short> expected, ReadOnlySpan<short> actual)
    {
        var worst = 0;
        var at = 0;
        for (var i = 0; i < expected.Length; i++)
        {
            var difference = Math.Abs(expected[i] - actual[i]);
            if (difference > worst)
            {
                worst = difference;
                at = i;
            }
        }

        Assert.True(worst <= Tolerance, $"the largest sample difference is {worst} at sample {at} (expected {expected[at]}, got {actual[at]}); the tolerance is {Tolerance}");
    }

    [Case]
    public static void A_mono_file_at_44100_Hz_decodes_to_the_reference_within_tolerance() =>
        AssertMatchesRecording("vorbis-mono-44100-q5", 1, 44100, 22050);

    [Case]
    public static void A_stereo_file_at_48000_Hz_with_coupled_channels_decodes_to_the_reference_within_tolerance() =>
        AssertMatchesRecording("vorbis-stereo-48000-q3", 2, 48000, 24000);

    [Case]
    public static void A_high_quality_stereo_file_decodes_to_the_reference_within_tolerance() =>
        AssertMatchesRecording("vorbis-stereo-44100-q8", 2, 44100, 22050);

    [Case]
    public static void A_low_quality_mono_file_at_22050_Hz_decodes_to_the_reference_within_tolerance() =>
        AssertMatchesRecording("vorbis-mono-22050-qm1", 1, 22050, 11025);

    private static (List<byte[]> Packets, List<long> Granules) SilentStream(int audioPackets, long finalGranule, int vendorLength = 20, int channels = 1)
    {
        List<byte[]> packets = [VorbisWriter.Identification(channels, 22050), VorbisWriter.Comment(vendorLength), VorbisWriter.Setup()];
        List<long> granules = [0, 0, 0];
        for (var i = 0; i < audioPackets; i++)
        {
            packets.Add(VorbisWriter.SilentPacket());
            granules.Add(i * 128L); // two 256-sample windows overlap by 128, so each packet after the first completes 128 more frames
        }

        granules[^1] = finalGranule;
        return (packets, granules);
    }

    [Case]
    public static void A_stream_of_silent_packets_decodes_to_the_frames_the_window_overlap_completes()
    {
        var (packets, granules) = SilentStream(40, 39 * 128);

        var clip = VorbisDecoder.Decode(VorbisWriter.Pages(packets, granules, segmentsPerPage: 7));

        Assert.Equal(1, clip.Channels);
        Assert.Equal(22050, clip.SampleRate);
        Assert.Equal(39 * 128, clip.FrameCount);
        Assert.True(clip.Samples.ToArray().All(s => s == 0), "silent packets must decode to zeros");
    }

    [Case]
    public static void The_last_granule_position_trims_the_final_frames()
    {
        var (packets, granules) = SilentStream(40, 4000);

        var clip = VorbisDecoder.Decode(VorbisWriter.Pages(packets, granules));

        Assert.Equal(4000, clip.FrameCount);
    }

    [Case]
    public static void A_header_packet_that_is_longer_than_a_page_continues_on_the_next_pages()
    {
        // 70000 bytes of vendor string span 275 lacing values: three pages of at most 100 segments, the packet continuing across each boundary.
        var (packets, granules) = SilentStream(10, 9 * 128, vendorLength: 70000);

        var clip = VorbisDecoder.Decode(VorbisWriter.Pages(packets, granules, segmentsPerPage: 100));

        Assert.Equal(9 * 128, clip.FrameCount);
    }

    [Case]
    public static void A_stream_cut_off_inside_its_last_page_plays_up_to_the_page_before()
    {
        var (packets, granules) = SilentStream(40, 39 * 128);
        var file = VorbisWriter.Pages(packets, granules, segmentsPerPage: 7);
        var starts = PageStarts(file);
        var previousGranule = BitConverter.ToInt64(file, starts[^2] + 6);
        Assert.Equal(34 * 128L, previousGranule); // seven packets per page: the page before the last ends with audio packet 34

        var clip = VorbisDecoder.Decode(file.AsSpan(0, starts[^1] + 20));

        Assert.Equal((int)previousGranule, clip.FrameCount);
    }

    private static List<int> PageStarts(byte[] file)
    {
        var starts = new List<int>();
        var at = 0;
        while (at < file.Length)
        {
            starts.Add(at);
            var length = 27 + file[at + 26];
            for (var i = 0; i < file[at + 26]; i++)
            {
                length += file[at + 27 + i];
            }

            at += length;
        }

        return starts;
    }

    [Case]
    public static void A_file_that_is_not_Ogg_Vorbis_or_is_damaged_fails_with_an_AudioDecodeException()
    {
        var (packets, granules) = SilentStream(8, 7 * 128);
        var good = VorbisWriter.Pages(packets, granules);
        Assert.Equal(7 * 128, VorbisDecoder.Decode(good).FrameCount);

        Assert.Throws<AudioDecodeException>(() => VorbisDecoder.Decode("RIFF....WAVEfmt "u8));
        Assert.Throws<AudioDecodeException>(() => VorbisDecoder.Decode(ReadOnlySpan<byte>.Empty));

        var flipped = (byte[])good.Clone();
        flipped[^1] ^= 0x40; // the last audio page's body: its checksum no longer matches
        Assert.Throws<AudioDecodeException>(() => VorbisDecoder.Decode(flipped));

        var starts = PageStarts(good);
        Assert.Throws<AudioDecodeException>(() => VorbisDecoder.Decode(good.AsSpan(0, starts[1]))); // the identification page alone
        Assert.Throws<AudioDecodeException>(() => VorbisDecoder.Decode(good.AsSpan(0, starts[2]))); // all three headers and no audio
    }

    [Case]
    public static void An_unsupported_stream_fails_with_an_AudioDecodeException()
    {
        var (packets, granules) = SilentStream(8, 7 * 128);

        var surround = VorbisWriter.Pages([VorbisWriter.Identification(3, 22050), .. packets.Skip(1)], granules);
        Assert.Throws<AudioDecodeException>(() => VorbisDecoder.Decode(surround));

        var future = VorbisWriter.Pages([VorbisWriter.Identification(1, 22050, version: 1), .. packets.Skip(1)], granules);
        Assert.Throws<AudioDecodeException>(() => VorbisDecoder.Decode(future));

        var oddBlocks = VorbisWriter.Pages([VorbisWriter.Identification(1, 22050, shortLog2: 9, longLog2: 8), .. packets.Skip(1)], granules);
        Assert.Throws<AudioDecodeException>(() => VorbisDecoder.Decode(oddBlocks));

        var floorZero = VorbisWriter.Pages([packets[0], packets[1], VorbisWriter.Setup(floorType: 0), .. packets.Skip(3)], granules);
        Assert.Throws<AudioDecodeException>(() => VorbisDecoder.Decode(floorZero));
    }

    [Case]
    public static void An_Ogg_Vorbis_file_bakes_into_a_clip_and_a_Game_can_pack_it_as_it_is()
    {
        var ogg = RecordedAudio.Bytes("vorbis-stereo-48000-q3.ogg");
        var direct = VorbisDecoder.Decode(ogg).Samples.ToArray();

        var baked = AudioClipFormat.Decode(AudioClipFormat.FromVorbis(ogg));
        var packed = AudioClipFormat.Decode(ogg);

        Assert.SequenceEqual(direct, baked.Samples.ToArray());
        Assert.SequenceEqual(direct, packed.Samples.ToArray());
        Assert.Equal(48000, packed.SampleRate);
        Assert.Equal(24000, packed.FrameCount);
        AssertWithinTolerance(RecordedAudio.Pcm("vorbis-stereo-48000-q3").AsSpan(0, 2 * 23872), packed.Samples[..(2 * 23872)]);
    }}

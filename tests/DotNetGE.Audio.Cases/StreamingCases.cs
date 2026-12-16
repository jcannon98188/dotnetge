using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Ecs;
using DotNetGE.Platform.Headless;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Audio.Cases;

/// <summary>
/// Audio Streams (ADR 0025): a long FLAC or Ogg Vorbis file that stays compressed in its Content Pack and is decoded in small chunks just ahead of playback, within a
/// per-Frame budget, and whose decoded audio the service gives back on a memory warning. The expected audio is always the same file decoded whole and played as a clip.
/// </summary>
public static class StreamingCases
{
    private const int HeaderLength = 32; // the baked stream header, AudioStreamFormat documents it
    private const int StepFrames = 480; // a Frame of 10 ms at the 48 kHz mix rate
    private static readonly double Tolerance = Tolerances.Of("mix-sample");

    private static readonly string[] Recordings =
    [
        "flac-mono-22050-noise.flac",
        "flac-mono-44100-level8.flac",
        "flac-stereo-44100-level0.flac",
        "flac-stereo-48000-level5.flac",
        "vorbis-mono-22050-qm1.ogg",
        "vorbis-mono-44100-q5.ogg",
        "vorbis-stereo-44100-q8.ogg",
        "vorbis-stereo-48000-q3.ogg",
    ];

    private static AudioOptions Roomy() => new() { StreamDecodeFramesPerFrame = 1 << 20 };

    private static AudioStream Open(byte[] file, MemoryContentArea? area = null)
    {
        var bytes = AudioStreamFormat.FromFile(file);
        area ??= new MemoryContentArea();
        area.Add("music.pack", bytes);
        return AudioStream.Open(area, "music.pack", 0, bytes.Length, bytes.AsSpan(0, Math.Min(bytes.Length, AudioStreamFormat.HeadLimit)));
    }

    /// <summary>A service on an Offline Backend that is stepped one 10 ms Frame at a time, keeping the mix and the events.</summary>
    private sealed class Run : IDisposable
    {
        private int _step;

        public Run(AudioOptions? options = null)
        {
            Rig = new Rig(AudioLayout.Mono, options);
        }

        public Rig Rig { get; }

        public AudioService Service => Rig.Service;

        public List<float> Mix { get; } = [];

        public List<AudioEvent> Events { get; } = [];

        public int Step => _step;

        public void Next()
        {
            Rig.Frame(_step * 10.0);
            Events.AddRange(Rig.Service.Events);
            Mix.AddRange(Rig.Backend.Render(StepFrames));
            _step++;
        }

        public void Until(Voice voice, int maxSteps)
        {
            for (var i = 0; i < maxSteps && (i == 0 || Service.IsPlaying(voice)); i++)
            {
                Next();
            }
        }

        public void Dispose() => Rig.Dispose();
    }

    /// <summary>The file decoded whole and played as a clip: what a stream of the same file must sound like.</summary>
    private static List<float> Reference(byte[] file, bool loop, int steps)
    {
        using var run = new Run();
        var parameters = PlayParameters.Default;
        parameters.Loop = loop;
        run.Service.Play(AudioClipFormat.Decode(file), parameters);
        for (var i = 0; i < steps; i++)
        {
            run.Next();
        }

        return run.Mix;
    }

    private static void AssertSame(IReadOnlyList<float> expected, IReadOnlyList<float> actual, int from, int to, string what)
    {
        for (var i = from; i < to; i++)
        {
            Assert.Near(expected[i], actual[i], Tolerance, what + " at frame " + i);
        }
    }

    [Case]
    public static void A_streamed_file_plays_as_the_same_audio_as_the_file_decoded_whole_and_played_as_a_clip()
    {
        foreach (var name in Recordings)
        {
            var file = RecordedAudio.Bytes(name);
            var clip = AudioClipFormat.Decode(file);
            var frames = (int)Math.Ceiling(clip.FrameCount * (double)AudioFormat.MixRate / clip.SampleRate);
            var steps = (frames / StepFrames) + 3;
            var expected = Reference(file, false, steps);

            using var run = new Run(Roomy());
            var voice = run.Service.Play(Open(file));
            Assert.False(voice.IsNone, name);
            for (var i = 0; i < steps; i++)
            {
                run.Next();
            }

            // The very last frames hold an interpolation towards the end of the data, which the two paths end differently.
            AssertSame(expected, run.Mix, 0, frames - 2, name);
            Assert.False(run.Service.IsPlaying(voice));
            Assert.Equal(0L, run.Service.StreamUnderruns);
            Assert.Equal(0L, run.Service.StreamFailures);
        }
    }

    [Case]
    public static void A_stream_reads_its_file_by_range_a_chunk_at_a_time_and_never_the_whole_entry()
    {
        var flac = BigFlac(30);
        var area = new MemoryContentArea(latencyPolls: 2);
        var stream = Open(flac, area);
        var entry = AudioStreamFormat.FromFile(flac).Length;
        Assert.True(entry > 100_000, "the entry is much longer than one chunk");
        Assert.Equal(0, area.Reads.Count); // opening the stream read nothing: the loader's head was handed over

        using var run = new Run(Roomy());
        var voice = run.Service.Play(stream);
        run.Until(voice, 400);

        Assert.False(run.Service.IsPlaying(voice));
        Assert.True(area.Reads.Count > 3, "the file is read in several ranges");
        var expectedOffset = HeaderLength + 42L; // the 32-byte header, then the FLAC marker and STREAMINFO
        foreach (var read in area.Reads)
        {
            Assert.Equal("music.pack", read.Name);
            Assert.Equal(expectedOffset, read.Offset);
            Assert.True(read.Length is > 0 and <= 32768, "a chunk, not the entry: " + read.Length);
            expectedOffset += read.Length;
        }

        Assert.Equal((long)entry, expectedOffset); // every byte of the file was read once
        Assert.Equal(0L, run.Service.StreamFailures);
    }

    [Case]
    public static void A_looping_stream_carries_on_from_the_end_of_the_file_to_its_start_without_a_gap()
    {
        var file = RecordedAudio.Bytes("flac-stereo-48000-level5.flac"); // 14400 frames: 3 passes need 90 Frames
        var steps = 90;
        var expected = Reference(file, true, steps);

        using var run = new Run(new AudioOptions { StreamDecodeFramesPerFrame = 3000, StreamLookaheadSeconds = 0.25 });
        var parameters = PlayParameters.Default;
        parameters.Loop = true;
        var voice = run.Service.Play(Open(file), parameters);
        for (var i = 0; i < steps; i++)
        {
            run.Next();
        }

        Assert.True(run.Service.IsPlaying(voice), "a looping stream does not finish");
        AssertSame(expected, run.Mix, 0, steps * StepFrames, "looped");
        Assert.Equal(0L, run.Service.StreamUnderruns);
    }

    [Case]
    public static void A_Frame_decodes_no_more_than_its_budget_plus_one_unit_and_the_audio_still_arrives_in_time()
    {
        var file = RecordedAudio.Bytes("flac-stereo-48000-level5.flac");
        var maxBlock = (file[10] << 8) | file[11]; // STREAMINFO's largest block, the most one unit completes
        var clip = AudioClipFormat.Decode(file);
        var steps = (clip.FrameCount / StepFrames) + 3;
        var expected = Reference(file, false, steps);

        const int budget = 1000;
        using var run = new Run(new AudioOptions { StreamDecodeFramesPerFrame = budget, StreamLookaheadSeconds = 0.05 });
        var voice = run.Service.Play(Open(file));
        var total = 0;
        var largest = 0;
        for (var i = 0; i < steps; i++)
        {
            run.Next();
            total += run.Service.StreamDecodedFrames;
            largest = Math.Max(largest, run.Service.StreamDecodedFrames);
        }

        Assert.True(largest <= budget + maxBlock, $"a Frame decoded {largest} frames; the bound is {budget} plus a unit of {maxBlock}");
        Assert.True(largest > budget / 2, "the budget is used, so the bound above is not trivially met");
        Assert.Equal(clip.FrameCount, total); // every frame decoded once, none twice
        Assert.False(run.Service.IsPlaying(voice));
        Assert.Equal(0L, run.Service.StreamUnderruns);
        AssertSame(expected, run.Mix, 0, clip.FrameCount - 2, "budgeted");
    }

    [Case]
    public static void A_stream_that_cannot_keep_up_runs_dry_reports_it_and_carries_on_when_the_decoder_catches_up()
    {
        var file = RecordedAudio.Bytes("flac-stereo-48000-level5.flac");
        // One unit per Frame feeds about 4000 frames a Frame, and a pitch of 24 eats 11520: the Voice must starve over and over.
        using var run = new Run(new AudioOptions { StreamDecodeFramesPerFrame = 1, StreamLookaheadSeconds = 0.1 });
        var parameters = PlayParameters.Default;
        parameters.Pitch = 24f;
        var voice = run.Service.Play(Open(file), parameters);
        run.Until(voice, 200);

        Assert.False(run.Service.IsPlaying(voice), "the Voice still finishes");
        Assert.True(run.Service.StreamUnderruns >= 1, "it ran dry");
        var underruns = run.Events.Where(e => e.Kind == AudioEventKind.StreamUnderrun).ToList();
        Assert.Equal((int)run.Service.StreamUnderruns, underruns.Count);
        Assert.True(underruns.All(e => e.Voice == voice), "each underrun names the Voice");
        Assert.Equal(1, run.Events.Count(e => e.Kind == AudioEventKind.SoundFinished));
        Assert.Equal(0L, run.Service.StreamFailures);
    }

    [Case]
    public static void A_memory_warning_gives_back_the_decoded_audio_and_the_stream_resumes_bit_exact_from_where_it_was()
    {
        ResumesAfterWarnings("flac-stereo-48000-level5.flac", false, [10]);
    }

    [Case]
    public static void A_Vorbis_stream_resumes_after_memory_warnings_from_a_checkpoint_with_its_overlap_restored()
    {
        // 23872 frames: a checkpoint falls at a page boundary near 12000 frames, and the second warning rewinds to it and decodes forward.
        ResumesAfterWarnings("vorbis-stereo-48000-q3.ogg", false, [8, 30]);
    }

    [Case]
    public static void A_looping_stream_resumes_after_a_memory_warning_in_its_second_pass()
    {
        ResumesAfterWarnings("flac-stereo-48000-level5.flac", true, [12, 40]);
    }

    /// <summary>
    /// Plays a stream and gives a memory warning after each of the listed Frames. The warning drops what is queued, so the Voice goes silent for the one Frame in
    /// which the mixer notices and the service decodes again; everything else must be the audio of the file decoded whole, shifted by those Frames of silence.
    /// </summary>
    private static void ResumesAfterWarnings(string name, bool loop, int[] afterSteps)
    {
        var file = RecordedAudio.Bytes(name);
        var clip = AudioClipFormat.Decode(file);
        var total = (loop ? 70 : (clip.FrameCount / StepFrames) + 3) + afterSteps.Length;
        var expected = Reference(file, loop, total);

        using var run = new Run(Roomy());
        var parameters = PlayParameters.Default;
        parameters.Loop = loop;
        var voice = run.Service.Play(Open(file), parameters);
        var silences = new List<int>(); // where in the mix each Frame of silence begins
        for (var i = 0; i < total; i++)
        {
            run.Next();
            if (Array.IndexOf(afterSteps, i + 1) >= 0)
            {
                var held = run.Service.StreamBufferedFrames;
                var released = run.Service.NotifyMemoryWarning();
                Assert.True(released > 0, "there was decoded audio to give back");
                Assert.Equal(held - StepFrames, released); // what the Update queued, less the Frame the speakers have since played
                Assert.Equal(0, run.Service.NotifyMemoryWarning()); // nothing is left to give back until it has been decoded again
                silences.Add(run.Mix.Count);
            }
        }

        Assert.Equal(afterSteps.Length, silences.Count);
        Assert.Equal(!loop, !run.Service.IsPlaying(voice));
        Assert.Equal(0L, run.Service.StreamUnderruns); // a Frame of silence the service asked for is not an underrun
        var cut = 0;
        var next = 0;
        var end = loop ? run.Mix.Count - (afterSteps.Length * StepFrames) : clip.FrameCount - 2;
        for (var i = 0; i < run.Mix.Count && i - cut < end; i++)
        {
            if (next < silences.Count && i == silences[next])
            {
                for (var j = 0; j < StepFrames; j++)
                {
                    Assert.Near(0, run.Mix[i + j], Tolerance, name + " silence after warning " + next + " at frame " + (i + j));
                }

                i += StepFrames - 1;
                cut += StepFrames;
                next++;
                continue;
            }

            Assert.Near(expected[i - cut], run.Mix[i], Tolerance, name + " at frame " + i + " after " + next + " warnings");
        }

        Assert.Equal(silences.Count, next);
    }

    [Case]
    public static void A_stream_whose_file_cannot_be_read_stops_counts_a_failure_and_its_Voice_finishes()
    {
        var area = new MemoryContentArea();
        var stream = Open(RecordedAudio.Bytes("flac-stereo-48000-level5.flac"), area);
        area.FailReadsAfterIndex("music.pack"); // every range of the file is past its first byte

        using var run = new Run(Roomy());
        var voice = run.Service.Play(stream);
        run.Until(voice, 20);

        Assert.False(run.Service.IsPlaying(voice));
        Assert.Equal(1L, run.Service.StreamFailures);
        Assert.Equal(1, run.Events.Count(e => e.Kind == AudioEventKind.SoundFinished));
    }

    [Case]
    public static void A_stream_with_a_damaged_frame_plays_what_came_before_it_then_stops_and_counts_a_failure()
    {
        var file = RecordedAudio.Bytes("flac-stereo-48000-level5.flac");
        var bytes = AudioStreamFormat.FromFile(file);
        bytes[(bytes.Length * 3) / 4] ^= 0x55; // a byte in the last quarter of the audio: the frame's CRC no longer matches
        var area = new MemoryContentArea();
        area.Add("music.pack", bytes);
        var stream = AudioStream.Open(area, "music.pack", 0, bytes.Length, bytes.AsSpan(0, HeaderLength + 42));

        using var run = new Run(Roomy());
        var voice = run.Service.Play(stream);
        run.Until(voice, 100);

        Assert.False(run.Service.IsPlaying(voice));
        Assert.Equal(1L, run.Service.StreamFailures);
        var played = run.Mix.Count(v => Math.Abs(v) > 1e-6);
        Assert.True(played > 5000 && played < 14400, "the audio before the damage played: " + played);
    }

    [Case]
    public static void A_stream_on_a_Backend_without_streams_is_read_whole_and_played_as_a_clip()
    {
        var file = RecordedAudio.Bytes("flac-stereo-48000-level5.flac");
        var expected = Reference(file, false, 40);

        using var rig = new Rig(AudioLayout.Mono);
        using var service = new AudioService(new NoStreamsBackend(rig.Backend));
        var stream = Open(file, new MemoryContentArea(latencyPolls: 1));
        var voice = service.Play(stream);
        var mix = new List<float>();
        for (var i = 0; i < 40; i++)
        {
            service.Update(TimeSpan.FromMilliseconds(i * 10), DotNetGE.Hosting.LifecycleState.Active, null);
            mix.AddRange(rig.Backend.Render(StepFrames));
        }

        Assert.False(service.IsPlaying(voice));
        // The clip starts after the Frame that finished reading the file, so find where the audio begins and compare from there.
        var start = Enumerable.Range(0, mix.Count).First(i => Math.Abs(mix[i]) > 1e-6);
        var origin = Enumerable.Range(0, expected.Count).First(i => Math.Abs(expected[i]) > 1e-6);
        Assert.True(start >= origin, "it does not start early");
        for (var i = 0; i < 14400 - 2 - (start - origin); i++)
        {
            Assert.Near(expected[origin + i], mix[start + i], Tolerance, "frame " + i);
        }

        Assert.Equal(0L, service.StreamFailures);
    }

    private sealed class NoStreamsBackend(OfflineAudioBackend inner) : IAudioBackend
    {
        public AudioLayout Layout => inner.Layout;

        public AudioCompletionQueue Completions => inner.Completions;

        public void AddClip(int clip, AudioClip data) => inner.AddClip(clip, data);

        public void RemoveClip(int clip) => inner.RemoveClip(clip);

        public void Submit(ReadOnlySpan<AudioCommand> commands, long ticks) => inner.Submit(commands, ticks);

        public void Dispose()
        {
        }
    }

    private sealed class StreamImporter : IAssetImporter
    {
        public string Kind => AudioStreamFormat.Kind;

        public int Version => 1;

        public byte[] Import(ImportContext context) => AudioStreamFormat.FromFile(context.Source);
    }

    [Case]
    public static void A_baked_stream_loads_through_the_Asset_Service_reading_only_its_head_and_plays_from_the_pack()
    {
        var samples = BigSignal(30 * 4096);
        var request = new BakeRequest { TargetProfile = "win-x64", EngineVersion = "0.1.0" };
        request.Importers.Add(new StreamImporter());
        request.Sources.Add(new ContentSource("music/theme.flac", BigFlac(30), AudioStreamFormat.Kind));
        var baked = ContentBaker.Bake(request);
        var area = new MemoryContentArea();
        foreach (var file in baked.Files)
        {
            area.Add(file.Key, file.Value);
        }

        var assets = new AssetService(area);
        assets.RegisterLoader(new AudioStreamLoader());
        assets.Mount();
        var theme = new AssetRef<AudioStream>(AssetId.FromPath("music/theme.flac"));
        assets.Load(theme);
        for (var pumps = 0; pumps < 200 && !(assets.LoadingCount == 0 && assets.IsMountSettled); pumps++)
        {
            assets.Pump();
        }

        Assert.True(assets.TryGet(theme, out var stream));
        Assert.Equal(1, stream!.Channels);
        Assert.Equal(48000, stream.SampleRate);
        Assert.Equal(30 * 4096, stream.FrameCount);
        var loading = area.Reads.ToArray();
        Assert.True(loading.Any(r => r.Length == AudioStreamFormat.HeadLimit), "the entry was read up to the limit and no further");
        Assert.True(loading.All(r => r.Length < 0 || r.Length <= AudioStreamFormat.HeadLimit), "no read of the whole entry");

        using var run = new Run(Roomy());
        run.Service.Assets = assets;
        var voice = run.Service.Play(stream);
        run.Until(voice, 400);

        Assert.False(run.Service.IsPlaying(voice));
        var playing = area.Reads.Skip(loading.Length).ToList();
        Assert.True(playing.Count > 3 && playing.All(r => r.Length is > 0 and <= 32768), "the pack was read in chunks while it played");
        for (var i = 0; i < samples.Length - 2; i++)
        {
            Assert.Near(samples[i] / 32768.0, run.Mix[i], Tolerance, "frame " + i);
        }
    }

    [Case]
    public static void An_Audio_Source_with_a_stream_starts_its_Voice_when_enough_is_decoded_and_stops_it_with_the_Entity()
    {
        var file = RecordedAudio.Bytes("flac-stereo-48000-level5.flac");
        var request = new BakeRequest { TargetProfile = "win-x64", EngineVersion = "0.1.0" };
        request.Importers.Add(new StreamImporter());
        request.Sources.Add(new ContentSource("music/theme.flac", file, AudioStreamFormat.Kind));
        var baked = ContentBaker.Bake(request);
        var area = new MemoryContentArea();
        foreach (var entry in baked.Files)
        {
            area.Add(entry.Key, entry.Value);
        }

        var assets = new AssetService(area);
        assets.RegisterLoader(new AudioStreamLoader());
        assets.Mount();
        var theme = new AssetRef<AudioStream>(AssetId.FromPath("music/theme.flac"));
        assets.Load(theme);
        for (var pumps = 0; pumps < 200 && !(assets.LoadingCount == 0 && assets.IsMountSettled); pumps++)
        {
            assets.Pump();
        }

        using var world = new World();
        using var rig = new Rig(AudioLayout.Mono, Roomy());
        rig.Service.Assets = assets;
        var entity = world.Create();
        var source = AudioSource.Create(theme);
        source.Flags = AudioSourceFlags.Playing | AudioSourceFlags.Loop;
        world.Add(entity, source);

        rig.Frame(0, world: world);
        Assert.Equal(1, rig.Service.VoiceCount);
        Assert.True(rig.Service.StreamBufferedFrames > 0, "it decoded ahead");
        Assert.True(rig.Backend.VoiceCount == 1, "and started the Voice");

        world.Get<AudioSource>(entity).Flags = AudioSourceFlags.None;
        rig.Frame(10, world: world);
        Assert.Equal(0, rig.Service.VoiceCount);
        Assert.Equal(0, rig.Backend.VoiceCount);
    }

    private static int[] BigSignal(int frames)
    {
        var samples = new int[frames];
        for (var i = 0; i < frames; i++)
        {
            samples[i] = (int)(Math.Sin(i * 0.05) * 10000) + (((i * 7919) % 2001) - 1000);
        }

        return samples;
    }

    /// <summary>A mono 48 kHz FLAC file of <paramref name="blocks"/> blocks of 4096 frames stored verbatim, so that it is long (two bytes a frame) whatever the signal.</summary>
    private static byte[] BigFlac(int blocks)
    {
        var samples = BigSignal(blocks * 4096);
        var writer = new FlacWriter(1, 48000, 16);
        for (var b = 0; b < blocks; b++)
        {
            writer.Frame([samples.AsSpan(b * 4096, 4096).ToArray()], 0, [new FlacChannel(FlacKind.Verbatim)]);
        }

        return writer.ToArray();
    }
}

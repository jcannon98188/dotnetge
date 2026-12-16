using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Threading.Tasks;

namespace DotNetGE.Audio.Browser.Host;

/// <summary>One Case of the Chromium suite.</summary>
internal sealed record ChromiumCase(string Name, Func<Task> Run);

/// <summary>
/// The Cases of the WebAudio Backend that need a real browser (ADR 0025, ADR 0033, ADR 0020): the Audio Lock before a user gesture, output after one, Voice
/// completions, pause-all, and the output of the engine compared with the Offline Backend's. They share one page, and so one user activation, which a browser never
/// takes back: the Case about the lock runs first and the rest run with the context allowed to run.
/// </summary>
[SupportedOSPlatform("browser")]
internal static class ChromiumCases
{
    private const string Prefix = "DotNetGE.Audio.Browser.ChromiumCases.";

    public static IReadOnlyList<ChromiumCase> All { get; } =
    [
        new(Prefix + "A_locked_context_reports_the_lock_stays_silent_and_plays_after_a_trusted_gesture", LockThenGesture),
        new(Prefix + "A_one_shot_Voice_reports_VoiceFinished_when_it_reaches_its_end", OneShotFinishes),
        new(Prefix + "A_stopped_Voice_reports_no_completion", StoppedReportsNothing),
        new(Prefix + "Pause_all_suspends_the_context_without_a_lock_and_resume_all_runs_it_again", PauseAndResume),
        new(Prefix + "A_sine_sweep_with_a_panned_start_matches_the_Offline_Backend", () => Equivalence(SineSweep, 26000)),
        new(Prefix + "Impulses_of_a_clip_at_half_the_mix_rate_match_the_Offline_Backend", () => Equivalence(ResampledImpulses, 6000)),
        new(Prefix + "A_looped_noise_Voice_that_starts_late_matches_the_Offline_Backend", () => Equivalence(LoopedNoise, 14000)),
        new(Prefix + "A_sine_played_at_a_pitch_between_whole_samples_matches_the_Offline_Backend", () => Equivalence(PitchedSine, 9000)),
        new(Prefix + "A_stereo_clip_is_split_into_the_two_output_channels_as_the_Offline_Backend_does", () => Equivalence(StereoClip, 4000)),
    ];

    // ---- the Cases of the browser itself ----

    private static async Task LockThenGesture()
    {
        var before = await Page.StateAsync();
        Require(before.State == "suspended", $"A browser starts an AudioContext suspended until a user gesture, but it is {before.State}.");

        using var session = new Session();
        await session.WaitForAsync(() => session.Seen.Any(c => c.Kind == AudioCompletionKind.LockChanged), "the Audio Lock to be reported");
        Require(session.Seen[0].Kind == AudioCompletionKind.LockChanged && session.Seen[0].Value == 1, "The first thing a locked engine reports is the lock.");

        session.Backend.AddClip(0, Tone(48000));
        session.Backend.Submit([Start(1, 0, loop: true, 1f, 1f)], 0);
        await Task.Delay(400);
        var locked = await Page.StateAsync();
        Require(locked.State == "suspended" && locked.Time == 0, $"The context ran without a gesture: {locked.State} at {locked.Time}.");
        Require(locked.Peak == 0, $"Sound reached the output while locked (peak {locked.Peak}).");
        Require(locked.Locked, "The engine does not say it is locked.");

        await Page.GestureAsync();
        await session.WaitForAsync(() => session.Seen.Any(c => c.Kind == AudioCompletionKind.LockChanged && c.Value == 0), "the lock to lift after the gesture");
        var running = await Page.StateAsync();
        Require(running.State == "running", $"The context did not run after the gesture: {running.State}.");

        await session.WaitForAsync(() => PeakAbove(0.2), "sound at the output");
        var playing = await Page.StateAsync();
        Require(playing.Time > 0 && playing.Voices == 1, $"Expected a running Voice and a moving clock, got {playing.Voices} Voices at {playing.Time}.");

        static async Task<bool> PeakAbove(double level) => (await Page.StateAsync()).Peak > level;
    }

    private static async Task OneShotFinishes()
    {
        using var session = new Session();
        session.Backend.AddClip(0, new AudioClip(Constant(4800, 8000), 1, 48000));
        session.Backend.Submit([Start(7, 0, loop: false, 1f, 1f)], 0);
        await session.WaitForAsync(() => session.Seen.Any(c => c.Kind == AudioCompletionKind.VoiceFinished), "the Voice to finish");
        var finished = session.Seen.Single(c => c.Kind == AudioCompletionKind.VoiceFinished);
        Require(finished.Voice == 7, $"Voice {finished.Voice} finished, not 7.");
        Require(finished.Frame >= 4800, $"The Voice finished at mix frame {finished.Frame}, before its 4800 frames could have played.");
    }

    private static async Task StoppedReportsNothing()
    {
        using var session = new Session();
        session.Backend.AddClip(0, new AudioClip(Constant(4800, 8000), 1, 48000));
        session.Backend.Submit([Start(3, 0, loop: true, 1f, 1f)], 0);
        await session.WaitForAsync(async () => (await Page.StateAsync()).Voices == 1, "the Voice to start");
        session.Backend.Submit([new AudioCommand { Kind = AudioCommandKind.StopVoice, Voice = 3 }], 0);
        await session.WaitForAsync(async () => (await Page.StateAsync()).Voices == 0, "the Voice to stop");
        await Task.Delay(300);
        session.Pump();
        Require(!session.Seen.Any(c => c.Kind == AudioCompletionKind.VoiceFinished), "A stopped Voice reported that it finished.");
    }

    private static async Task PauseAndResume()
    {
        using var session = new Session();
        session.Backend.AddClip(0, Tone(48000));
        session.Backend.Submit([Start(5, 0, loop: true, 1f, 1f)], 0);
        await session.WaitForAsync(async () => (await Page.StateAsync()).Time > 0.05, "the clock to move");

        session.Backend.Submit([new AudioCommand { Kind = AudioCommandKind.PauseAll }], 0);
        await session.WaitForAsync(async () => (await Page.StateAsync()).State == "suspended", "the context to suspend");
        var paused = await Page.StateAsync();
        await Task.Delay(200);
        Require((await Page.StateAsync()).Time == paused.Time, "The clock moved while paused.");
        Require(!paused.Locked, "A pause is not an Audio Lock.");
        session.Pump();
        Require(!session.Seen.Any(c => c.Kind == AudioCompletionKind.LockChanged), "Pause-all reported a lock.");

        session.Backend.Submit([new AudioCommand { Kind = AudioCommandKind.ResumeAll }], 0);
        await session.WaitForAsync(async () => (await Page.StateAsync()).Time > paused.Time + 0.05, "the clock to move again");
        session.Pump();
        Require(!session.Seen.Any(c => c.Kind == AudioCompletionKind.LockChanged), "Resume-all reported a lock.");
        var resumed = await Page.StateAsync();
        Require(resumed.Voices == 1, "The Voice did not survive the pause.");
    }

    // ---- the output of the engine against the Offline Backend ----

    private static async Task Equivalence(Action<IAudioBackend> scene, int frames)
    {
        var tolerance = Tolerances.Of("webaudio-sample");
        using var reference = new OfflineAudioBackend();
        scene(reference);
        var expected = reference.Render(frames);

        var recording = new RecordingHost();
        using (var backend = new WebAudioBackend(recording))
        {
            scene(backend);
        }

        var actual = await Page.RenderAsync(2, frames, recording.Messages);
        Require(actual.Length == expected.Length, $"The page rendered {actual.Length} samples, not {expected.Length}.");
        var worst = 0.0;
        var at = 0;
        var loud = 0.0;
        for (var i = 0; i < expected.Length; i++)
        {
            loud = Math.Max(loud, Math.Abs(expected[i]));
            var difference = Math.Abs(actual[i] - expected[i]);
            if (float.IsNaN(difference))
            {
                difference = float.PositiveInfinity; // a sample that is not a number is as wrong as can be, and must not slip past a comparison
            }

            if (difference > worst)
            {
                worst = difference;
                at = i;
            }
        }

        Require(loud > 0.05, $"The reference is nearly silent (peak {loud}), so the comparison would prove nothing.");
        Require(actual.Max(x => Math.Abs(x)) > 0.05f, "The page rendered silence.");
        Require(worst <= tolerance,$"The largest difference is {worst} at frame {at / 2} channel {at % 2} (expected {expected[at]}, got {actual[at]}); the tolerance is {tolerance}.");
    }

    private static void SineSweep(IAudioBackend backend)
    {
        var samples = new short[24000];
        for (var i = 0; i < samples.Length; i++)
        {
            var t = i / 48000.0;
            samples[i] = (short)Math.Round(Math.Sin(2 * Math.PI * (100 + (3900 / 0.5 / 2 * t)) * t) * 0.6 * 32767);
        }

        backend.AddClip(0, new AudioClip(samples, 1, 48000));
        backend.Submit([Start(1, 0, loop: false, 0.8f, 0.3f)], 0);
    }

    private static void ResampledImpulses(IAudioBackend backend)
    {
        var samples = new short[2400];
        foreach (var at in new[] { 100, 500, 1000, 2000 })
        {
            samples[at] = 20000;
        }

        backend.AddClip(0, new AudioClip(samples, 1, 24000));
        backend.Submit([Start(1, 0, loop: false, 1f, 0.5f)], 0);
    }

    private static void LoopedNoise(IAudioBackend backend)
    {
        var samples = new short[1000];
        var state = 12345u;
        for (var i = 0; i < samples.Length; i++)
        {
            state = unchecked((state * 1664525u) + 1013904223u);
            samples[i] = (short)(((state >> 16) & 0x7FFF) - 0x4000);
        }

        backend.AddClip(0, new AudioClip(samples, 1, 48000));
        var start = Start(1, 0, loop: true, 0.9f, 0.1f);
        start.Ticks = 1_000_000; // 0.1 s, frame 4800
        backend.Submit([start], 0);
    }

    private static void PitchedSine(IAudioBackend backend)
    {
        // A pitch of 1.3 reads the clip at positions that are never whole or half samples, so the interpolation itself is compared.
        var samples = new short[4000];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (short)Math.Round(Math.Sin(2 * Math.PI * 3000 * i / 48000.0) * 0.7 * 32767);
        }

        backend.AddClip(0, new AudioClip(samples, 1, 48000));
        var start = Start(1, 0, loop: false, 0.7f, 0.7f);
        start.Pitch = 1.3f;
        backend.Submit([start], 0);
    }

    private static void StereoClip(IAudioBackend backend)
    {
        var samples = new short[2 * 2000];
        for (var i = 0; i < 2000; i++)
        {
            samples[2 * i] = (short)(i * 10);
            samples[(2 * i) + 1] = (short)(-12000 + (i * 3));
        }

        backend.AddClip(0, new AudioClip(samples, 2, 48000));
        backend.Submit([Start(1, 0, loop: false, 0.5f, 1f)], 0);
    }

    // ---- helpers ----

    private static AudioCommand Start(ulong voice, int clip, bool loop, float left, float right)
    {
        var command = new AudioCommand
        {
            Kind = AudioCommandKind.StartVoice,
            Flags = loop ? AudioCommandFlags.Loop : AudioCommandFlags.None,
            Voice = voice,
            Clip = clip,
            Pitch = 1f,
        };
        command.Gains[0] = left;
        command.Gains[1] = right;
        return command;
    }

    private static AudioClip Tone(int frames)
    {
        var samples = new short[frames];
        for (var i = 0; i < frames; i++)
        {
            samples[i] = (short)Math.Round(Math.Sin(2 * Math.PI * 440 * i / 48000.0) * 0.5 * 32767);
        }

        return new AudioClip(samples, 1, 48000);
    }

    private static short[] Constant(int frames, short value)
    {
        var samples = new short[frames];
        Array.Fill(samples, value);
        return samples;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}

/// <summary>A Backend over the browser's host, and what the Backend has said, read off its queue the way the Audio Service would.</summary>
[SupportedOSPlatform("browser")]
internal sealed class Session : IDisposable
{
    public Session()
    {
        Backend = new WebAudioBackend(new BrowserAudioHost());
    }

    public WebAudioBackend Backend { get; }

    public List<AudioCompletion> Seen { get; } = [];

    public void Pump()
    {
        Backend.Poll();
        while (Backend.Completions.TryDequeue(out var completion))
        {
            Seen.Add(completion);
        }
    }

    public Task WaitForAsync(Func<bool> condition, string what) => WaitForAsync(() => Task.FromResult(condition()), what);

    public Task WaitForAsync(Func<Task<bool>> condition, string what) => WaitForAsync(async () => await condition(), what, TimeSpan.FromSeconds(8));

    private async Task WaitForAsync(Func<Task<bool>> condition, string what, TimeSpan limit)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            Pump();
            if (await condition())
            {
                return;
            }

            if (clock.Elapsed > limit)
            {
                throw new TimeoutException($"Timed out after {limit.TotalSeconds} s waiting for {what}.");
            }

            await Task.Delay(25);
        }
    }

    public void Dispose() => Backend.Dispose();
}

/// <summary>A host that only keeps the messages the Backend sends, to be played on the page's offline context.</summary>
internal sealed class RecordingHost : IWebAudioHost
{
    public List<byte[]> Messages { get; } = [];

    public void Open(int channels)
    {
    }

    public void Send(ReadOnlySpan<byte> message) => Messages.Add(message.ToArray());

    public int Drain(Span<byte> destination) => 0;

    public void Dispose()
    {
    }
}

/// <summary>Reads the named tolerances from the embedded <c>tolerances.json</c> (ADR 0020).</summary>
internal static class Tolerances
{
    public static double Of(string name)
    {
        using var stream = typeof(Tolerances).Assembly.GetManifestResourceStream("tolerances.json")
            ?? throw new InvalidOperationException("Missing embedded resource tolerances.json");
        using var reader = new StreamReader(stream);
        using var doc = JsonDocument.Parse(reader.ReadToEnd());
        return doc.RootElement.GetProperty("tolerances").GetProperty(name).GetProperty("value").GetDouble();
    }
}

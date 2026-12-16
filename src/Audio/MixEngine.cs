using System;
using System.Collections.Generic;

namespace DotNetGE.Audio;

/// <summary>
/// The managed mixer core every in-process Backend shares (ADR 0025): it holds the Voices an Audio Backend was told to play, advances them on a mix clock and,
/// when given an output buffer, mixes them in float at <see cref="AudioFormat.MixRate"/>. It is single-threaded; a Backend with a device thread owns it from that
/// thread. The output does not depend on how a render is split into calls: every gain ramp, start and loop wrap is measured in mix frames.
/// </summary>
internal sealed class MixEngine
{
    private sealed class Playing
    {
        public ulong Id;
        public AudioClip Clip = null!;
        public long StartFrame;
        public double Position;
        public double BaseStep;
        public float Pitch;
        public bool Loop;
        public AudioGains Current;
        public AudioGains Target;
        public AudioGains Delta;
        public int RampLeft;
    }

    private readonly Dictionary<int, AudioClip> _clips = [];
    private readonly List<Playing> _voices;
    private readonly Stack<Playing> _free;
    private readonly bool _bounded;
    private readonly AudioCompletionQueue _completions;
    private readonly int _channels;

    /// <summary>Creates an engine. With <paramref name="maxVoices"/> above zero every Voice object is made now and a Voice start past that many is refused, so the engine never allocates while mixing (the Software Backend's audio thread); zero grows on demand.</summary>
    public MixEngine(AudioLayout layout, AudioCompletionQueue completions, int maxVoices = 0)
    {
        _channels = AudioFormat.ChannelCount(layout);
        _completions = completions;
        _bounded = maxVoices > 0;
        _voices = new List<Playing>(maxVoices);
        _free = new Stack<Playing>(maxVoices);
        for (var i = 0; i < maxVoices; i++)
        {
            _free.Push(new Playing());
        }
    }

    /// <summary>The mix clock in frames: how many frames have been rendered while neither paused nor denied.</summary>
    public long Clock { get; private set; }

    /// <summary>True between a pause-all and its resume: the clock and every Voice are frozen and the output is silent.</summary>
    public bool Paused { get; private set; }

    /// <summary>True while the platform denies output: the clock and every Voice are frozen and the output is silent.</summary>
    public bool Denied { get; private set; }

    /// <summary>Starts or stops denying output, and reports the change through the completion queue.</summary>
    public void SetDenied(bool denied)
    {
        if (Denied == denied)
        {
            return;
        }

        Denied = denied;
        _completions.TryEnqueue(new AudioCompletion { Kind = AudioCompletionKind.LockChanged, Frame = Clock, Value = denied ? 1 : 0 });
    }

    /// <summary>How many Voices are scheduled or playing.</summary>
    public int VoiceCount => _voices.Count;

    public void AddClip(int id, AudioClip clip) => _clips[id] = clip;

    public void RemoveClip(int id) => _clips.Remove(id);

    /// <summary>Starts or stops denying output without reporting it: the caller reports the change itself, from a thread that owns the completion queue's producer side.</summary>
    public void SetDeniedQuietly(bool denied) => Denied = denied;

    public void Apply(in AudioCommand command) =>
        Apply(in command, command.Kind == AudioCommandKind.StartVoice && _clips.TryGetValue(command.Clip, out var found) ? found : null);

    /// <summary>Applies a command; <paramref name="clip"/> is the clip a <see cref="AudioCommandKind.StartVoice"/> plays, resolved by the caller (null: no such clip).</summary>
    public void Apply(in AudioCommand command, AudioClip? clip)
    {
        switch (command.Kind)
        {
            case AudioCommandKind.StartVoice:
                if (clip is not null)
                {
                    Start(command, clip);
                }

                break;
            case AudioCommandKind.StopVoice:
                for (var i = _voices.Count - 1; i >= 0; i--)
                {
                    if (_voices[i].Id == command.Voice)
                    {
                        Retire(i);
                    }
                }

                break;
            case AudioCommandKind.UpdateVoice:
                Update(command);
                break;
            case AudioCommandKind.PauseAll:
                Paused = true;
                break;
            case AudioCommandKind.ResumeAll:
                Paused = false;
                break;
        }
    }

    /// <summary>
    /// Mixes <paramref name="frames"/> frames into <paramref name="output"/> (interleaved, one slot per channel of the layout), adding to what is already there.
    /// An empty <paramref name="output"/> discards the audio and only advances the clock and the Voices, which is how a virtual-clock Backend runs. While paused
    /// or denied nothing advances and silence is written.
    /// </summary>
    public void Render(Span<float> output, int frames)
    {
        var discard = output.IsEmpty;
        var done = 0;
        while (done < frames)
        {
            if (Paused || Denied)
            {
                if (!discard)
                {
                    output[(done * _channels)..(frames * _channels)].Clear();
                }

                return;
            }

            var chunk = Math.Min(frames - done, AudioFormat.MixBlockFrames - (int)(Clock % AudioFormat.MixBlockFrames));
            var window = discard ? default : output.Slice(done * _channels, chunk * _channels);
            if (!discard)
            {
                window.Clear();
            }

            for (var i = _voices.Count - 1; i >= 0; i--)
            {
                if (Mix(_voices[i], window, chunk))
                {
                    Retire(i);
                }
            }

            Clock += chunk;
            done += chunk;
        }
    }

    private void Start(in AudioCommand command, AudioClip clip)
    {
        Playing voice;
        if (_free.Count > 0)
        {
            voice = _free.Pop();
        }
        else if (_bounded)
        {
            // Out of Voice objects: refuse the start, and tell the service so that it does not wait for a Voice that will never play.
            _completions.TryEnqueue(new AudioCompletion { Kind = AudioCompletionKind.VoiceFinished, Voice = command.Voice, Frame = Clock });
            return;
        }
        else
        {
            voice = new Playing();
        }

        voice.Id = command.Voice;
        voice.Clip = clip;
        voice.StartFrame = AudioFormat.FramesFromTicks(command.Ticks);
        voice.Position = 0;
        voice.BaseStep = clip.SampleRate / (double)AudioFormat.MixRate;
        voice.Pitch = command.Pitch > 0f ? command.Pitch : 1f;
        voice.Loop = (command.Flags & AudioCommandFlags.Loop) != 0;
        voice.Current = command.Gains;
        voice.Target = command.Gains;
        voice.Delta = default;
        voice.RampLeft = 0;
        _voices.Add(voice);
    }

    // Takes the Voice at an index out of the mix and keeps its object for the next start.
    private void Retire(int index)
    {
        var voice = _voices[index];
        _voices.RemoveAt(index);
        voice.Clip = null!;
        _free.Push(voice);
    }

    private void Update(in AudioCommand command)
    {
        foreach (var voice in _voices)
        {
            if (voice.Id != command.Voice)
            {
                continue;
            }

            if (command.Pitch > 0f)
            {
                voice.Pitch = command.Pitch;
            }

            voice.Target = command.Gains;
            for (var c = 0; c < AudioFormat.MaxChannels; c++)
            {
                voice.Delta[c] = (command.Gains[c] - voice.Current[c]) / AudioFormat.MixBlockFrames;
            }

            voice.RampLeft = AudioFormat.MixBlockFrames;
            return;
        }
    }

    // Mixes one chunk of one Voice and returns true when the Voice finished in it.
    private bool Mix(Playing voice, Span<float> window, int chunk)
    {
        var first = (int)Math.Clamp(voice.StartFrame - Clock, 0, chunk);
        if (first >= chunk)
        {
            return false;
        }

        var samples = voice.Clip.Samples;
        var clipChannels = voice.Clip.Channels;
        var length = voice.Clip.FrameCount;
        var step = voice.BaseStep * voice.Pitch;
        var discard = window.IsEmpty;
        var position = voice.Position;

        for (var i = first; i < chunk; i++)
        {
            if (position >= length || length == 0)
            {
                if (!voice.Loop || length == 0)
                {
                    voice.Position = position;
                    Finish(voice, Clock + i);
                    return true;
                }

                position %= length;
            }

            if (!discard)
            {
                var index = (int)position;
                var frac = (float)(position - index);
                var next = index + 1;
                if (next >= length)
                {
                    next = voice.Loop ? 0 : -1;
                }

                var o = i * _channels;
                if (clipChannels == 1)
                {
                    var a = samples[index] / 32768f;
                    var b = next < 0 ? 0f : samples[next] / 32768f;
                    var s = a + ((b - a) * frac);
                    for (var c = 0; c < _channels; c++)
                    {
                        window[o + c] += s * voice.Current[c];
                    }
                }
                else
                {
                    var la = samples[index * 2] / 32768f;
                    var ra = samples[(index * 2) + 1] / 32768f;
                    var lb = next < 0 ? 0f : samples[next * 2] / 32768f;
                    var rb = next < 0 ? 0f : samples[(next * 2) + 1] / 32768f;
                    var l = la + ((lb - la) * frac);
                    var r = ra + ((rb - ra) * frac);
                    if (_channels == 1)
                    {
                        window[o] += (l + r) * 0.5f * voice.Current[0];
                    }
                    else
                    {
                        window[o] += l * voice.Current[0];
                        window[o + 1] += r * voice.Current[1];
                    }
                }
            }

            if (voice.RampLeft > 0)
            {
                for (var c = 0; c < _channels; c++)
                {
                    voice.Current[c] += voice.Delta[c];
                }

                if (--voice.RampLeft == 0)
                {
                    voice.Current = voice.Target;
                }
            }

            position += step;
        }

        voice.Position = position;
        return false;
    }

    private void Finish(Playing voice, long frame) =>
        _completions.TryEnqueue(new AudioCompletion { Kind = AudioCompletionKind.VoiceFinished, Voice = voice.Id, Frame = frame });
}

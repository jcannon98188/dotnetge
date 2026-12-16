using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using DotNetGE.Audio;

namespace DotNetGE.Audio.Cases;

/// <summary>Reads the named tolerances from the assembly's embedded <c>tolerances.json</c>, so the values are the same on every host (CoreCLR, NativeAOT, Mono WASM).</summary>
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

/// <summary>Builders for test sound.</summary>
internal static class Sound
{
    public static short[] Sine(int frames, double hz, double amplitude = 0.5)
    {
        var samples = new short[frames];
        for (var i = 0; i < frames; i++)
        {
            samples[i] = (short)Math.Round(Math.Sin(2 * Math.PI * hz * i / AudioFormat.MixRate) * amplitude * 32767);
        }

        return samples;
    }

    public static short[] Constant(int frames, short value)
    {
        var samples = new short[frames];
        Array.Fill(samples, value);
        return samples;
    }

    /// <summary>Sample i is <c>i * step</c>, so an interpolated value is easy to work out by hand.</summary>
    public static short[] Ramp(int frames, int step)
    {
        var samples = new short[frames];
        for (var i = 0; i < frames; i++)
        {
            samples[i] = (short)(i * step);
        }

        return samples;
    }

    public static AudioClip Mono(short[] samples, int rate = AudioFormat.MixRate) => new(samples, 1, rate);

    /// <summary>A RIFF/WAVE file written byte by byte: <paramref name="format"/> is the format tag, <paramref name="data"/> the raw sample bytes.</summary>
    public static byte[] Wav(ushort format, ushort channels, uint rate, ushort bits, byte[] data, bool extensible = false, byte[]? extraChunk = null)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("RIFF"u8);
        w.Write(0u);
        w.Write("WAVE"u8);
        if (extraChunk is not null)
        {
            w.Write("LIST"u8);
            w.Write((uint)extraChunk.Length);
            w.Write(extraChunk);
            if ((extraChunk.Length & 1) != 0)
            {
                w.Write((byte)0);
            }
        }

        w.Write("fmt "u8);
        w.Write(extensible ? 40u : 16u);
        w.Write(extensible ? (ushort)0xFFFE : format);
        w.Write(channels);
        w.Write(rate);
        w.Write(rate * channels * (uint)(bits / 8));
        w.Write((ushort)(channels * (bits / 8)));
        w.Write(bits);
        if (extensible)
        {
            w.Write((ushort)22);
            w.Write(bits);
            w.Write(0u);
            w.Write(format);
            w.Write(new byte[14]);
        }

        w.Write("data"u8);
        w.Write((uint)data.Length);
        w.Write(data);
        w.Flush();
        return stream.ToArray();
    }

    public static byte[] Pcm16(params short[] samples)
    {
        var bytes = new byte[samples.Length * 2];
        for (var i = 0; i < samples.Length; i++)
        {
            BitConverter.TryWriteBytes(bytes.AsSpan(i * 2), samples[i]);
        }

        return bytes;
    }
}

/// <summary>An Audio Backend that forwards to an <see cref="OfflineAudioBackend"/> and keeps every batch it was given, so a Case can see exactly what the service sent.</summary>
internal sealed class RecordingBackend : IAudioBackend
{
    public RecordingBackend(AudioLayout layout = AudioLayout.Stereo)
    {
        Inner = new OfflineAudioBackend(layout);
    }

    public OfflineAudioBackend Inner { get; }

    public List<(long Ticks, AudioCommand[] Commands)> Batches { get; } = [];

    public AudioLayout Layout => Inner.Layout;

    public AudioCompletionQueue Completions => Inner.Completions;

    public void AddClip(int clip, AudioClip data) => Inner.AddClip(clip, data);

    public void RemoveClip(int clip) => Inner.RemoveClip(clip);

    public AudioStreamQueue? AddStream(int stream, int channels, int sampleRate, int capacityFrames) => Inner.AddStream(stream, channels, sampleRate, capacityFrames);

    public void RemoveStream(int stream) => Inner.RemoveStream(stream);

    public void Submit(ReadOnlySpan<AudioCommand> commands, long ticks)
    {
        Batches.Add((ticks, commands.ToArray()));
        Inner.Submit(commands, ticks);
    }

    public void Dispose() => Inner.Dispose();
}

/// <summary>An Audio Service over an Offline Backend whose Frames are stepped by hand on a clock the Case controls.</summary>
internal sealed class Rig : IDisposable
{
    public Rig(AudioLayout layout = AudioLayout.Stereo, AudioOptions? options = null)
    {
        Backend = new OfflineAudioBackend(layout);
        Service = new AudioService(Backend, options);
    }

    public OfflineAudioBackend Backend { get; }

    public AudioService Service { get; }

    public TimeSpan Now { get; private set; }

    /// <summary>Runs a Frame at the time <paramref name="at"/> (milliseconds on the layer clock).</summary>
    public void Frame(double at, DotNetGE.Hosting.LifecycleState lifecycle = DotNetGE.Hosting.LifecycleState.Active, DotNetGE.Ecs.World? world = null)
    {
        Now = TimeSpan.FromMilliseconds(at);
        Service.Update(Now, lifecycle, world);
    }

    public void Dispose() => Service.Dispose();
}

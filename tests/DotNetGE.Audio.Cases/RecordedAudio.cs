using System;
using System.IO;

namespace DotNetGE.Audio.Cases;

/// <summary>
/// The compressed inputs and the Recorded Oracle Outputs of the decoder Cases (ADR 0020): <c>tests/recordings/audio</c> holds each FLAC or Ogg Vorbis file and the
/// PCM that the pinned ffmpeg (libFLAC-compatible FLAC decoder; the libvorbis decoder) produced from it, embedded so every host reads the same bytes without an Oracle.
/// </summary>
internal static class RecordedAudio
{
    /// <summary>The bytes of an embedded recording file, such as <c>flac-mono-44100-level8.flac</c>.</summary>
    public static byte[] Bytes(string file)
    {
        using var stream = typeof(RecordedAudio).Assembly.GetManifestResourceStream("audio/" + file)
            ?? throw new InvalidOperationException("Missing embedded recording audio/" + file);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    /// <summary>The recorded Oracle output <paramref name="name"/><c>.pcm</c> as interleaved 16-bit samples.</summary>
    public static short[] Pcm(string name)
    {
        var bytes = Bytes(name + ".pcm");
        var samples = new short[bytes.Length / 2];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (short)(bytes[2 * i] | (bytes[(2 * i) + 1] << 8));
        }

        return samples;
    }
}

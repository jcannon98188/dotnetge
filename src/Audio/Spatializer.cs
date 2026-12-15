using System;
using System.Numerics;

namespace DotNetGE.Audio;

/// <summary>The panning and distance maths of the Audio Service (ADR 0025): equal-power stereo, a cosine-lobe panner for 5.1 and 7.1, and clamped inverse-distance attenuation.</summary>
internal static class Spatializer
{
    // Speaker azimuths in degrees, 0 straight ahead and positive to the right, in the channel order of each layout. NaN marks the low-frequency channel, which panning leaves silent.
    private static readonly float[] Azimuth51 = [-30f, 30f, 0f, float.NaN, -110f, 110f];
    private static readonly float[] Azimuth71 = [-30f, 30f, 0f, float.NaN, -150f, 150f, -90f, 90f];

    /// <summary>Gains that place a mono source at <paramref name="azimuth"/> radians (0 ahead, positive to the right), each scaled by <paramref name="gain"/>.</summary>
    public static AudioGains Pan(AudioLayout layout, float azimuth, float gain)
    {
        var gains = default(AudioGains);
        switch (layout)
        {
            case AudioLayout.Mono:
                gains[0] = gain;
                break;
            case AudioLayout.Stereo:
                var pan = Math.Clamp(MathF.Sin(azimuth), -1f, 1f);
                var angle = (pan + 1f) * MathF.PI / 4f;
                gains[0] = gain * MathF.Cos(angle);
                gains[1] = gain * MathF.Sin(angle);
                break;
            default:
                Lobes(layout == AudioLayout.Surround51 ? Azimuth51 : Azimuth71, azimuth, gain, ref gains);
                break;
        }

        return gains;
    }

    /// <summary>Gains for a stereo source, which is not positioned: it plays straight through, and a balance of -1 to 1 attenuates the opposite side.</summary>
    public static AudioGains Balance(AudioLayout layout, float balance, float gain)
    {
        var gains = default(AudioGains);
        if (layout == AudioLayout.Mono)
        {
            gains[0] = gain;
            return gains;
        }

        balance = Math.Clamp(balance, -1f, 1f);
        gains[0] = gain * Math.Min(1f, 1f - balance);
        gains[1] = gain * Math.Min(1f, 1f + balance);
        return gains;
    }

    /// <summary>The clamped inverse-distance gain: 1 up to <paramref name="min"/>, then <c>min / (min + rolloff * (d - min))</c>, held at its value beyond <paramref name="max"/>.</summary>
    public static float Attenuation(float distance, float min, float max, float rolloff)
    {
        min = Math.Max(min, 1e-4f);
        distance = Math.Clamp(distance, min, Math.Max(max, min));
        return min / (min + (Math.Max(rolloff, 0f) * (distance - min)));
    }

    /// <summary>The azimuth of <paramref name="source"/> as heard by a listener at <paramref name="position"/> facing <paramref name="forward"/> with <paramref name="up"/> above; 0 when they coincide.</summary>
    public static float AzimuthOf(Vector3 source, Vector3 position, Vector3 forward, Vector3 up)
    {
        var relative = source - position;
        var right = Vector3.Cross(forward, up);
        if (right.LengthSquared() < 1e-12f || relative.LengthSquared() < 1e-12f)
        {
            return 0f;
        }

        right = Vector3.Normalize(right);
        var ahead = Vector3.Normalize(Vector3.Cross(up, right));
        return MathF.Atan2(Vector3.Dot(relative, right), Vector3.Dot(relative, ahead));
    }

    private static void Lobes(float[] speakers, float azimuth, float gain, ref AudioGains gains)
    {
        Span<float> weights = stackalloc float[speakers.Length];
        var sum = 0f;
        for (var i = 0; i < speakers.Length; i++)
        {
            if (float.IsNaN(speakers[i]))
            {
                continue;
            }

            var cos = MathF.Cos(azimuth - (speakers[i] * MathF.PI / 180f));
            var w = cos > 0f ? cos * cos : 0f;
            weights[i] = w;
            sum += w * w;
        }

        var norm = sum > 0f ? 1f / MathF.Sqrt(sum) : 0f;
        for (var i = 0; i < speakers.Length; i++)
        {
            gains[i] = gain * weights[i] * norm;
        }
    }
}

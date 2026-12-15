using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using DotNetGE.Assets;

namespace DotNetGE.Audio;

/// <summary>
/// One Bus of a <see cref="Mixer"/>: a named gain stage that Voices play into and other Buses feed (ADR 0025). A Voice's gain passes through its Bus and every
/// parent up to the master Bus.
/// </summary>
[UnstableApi]
public sealed class MixerBus
{
    /// <summary>Creates a Bus definition.</summary>
    /// <param name="name">The unique name Games play into the Bus by.</param>
    /// <param name="parent">The index of the parent Bus, which must come earlier in the Mixer; -1 for the master Bus, which is the first.</param>
    /// <param name="gain">The default linear gain, zero or more.</param>
    /// <param name="muted">Whether the Bus starts muted.</param>
    /// <param name="duckedBy">The index of a Bus whose activity ducks this one, or -1.</param>
    /// <param name="duckGain">The factor this Bus's gain is multiplied by while the ducking Bus has a playing Voice, from 0 to 1.</param>
    public MixerBus(string name, int parent = -1, float gain = 1f, bool muted = false, int duckedBy = -1, float duckGain = 1f)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentOutOfRangeException.ThrowIfLessThan(parent, -1);
        ArgumentOutOfRangeException.ThrowIfLessThan(duckedBy, -1);
        if (!(gain >= 0f) || float.IsInfinity(gain))
        {
            throw new ArgumentOutOfRangeException(nameof(gain), gain, "A Bus gain is a finite number, zero or more.");
        }

        if (!(duckGain >= 0f && duckGain <= 1f))
        {
            throw new ArgumentOutOfRangeException(nameof(duckGain), duckGain, "A ducking factor is between 0 and 1.");
        }

        Name = name;
        Parent = parent;
        Gain = gain;
        Muted = muted;
        DuckedBy = duckedBy;
        DuckGain = duckGain;
    }

    /// <summary>The Bus's unique name.</summary>
    public string Name { get; }

    /// <summary>The index of the parent Bus, or -1 for the master Bus.</summary>
    public int Parent { get; }

    /// <summary>The default linear gain.</summary>
    public float Gain { get; }

    /// <summary>Whether the Bus starts muted.</summary>
    public bool Muted { get; }

    /// <summary>The index of the Bus whose activity ducks this one, or -1.</summary>
    public int DuckedBy { get; }

    /// <summary>The factor applied to this Bus while the Bus named by <see cref="DuckedBy"/> has a playing Voice.</summary>
    public float DuckGain { get; }
}

/// <summary>
/// The Mixer Asset (ADR 0025): a tree of Buses with default gains, mute and ducking. It is data only and immutable; the Audio Service keeps the live gains, which a
/// Game changes at run time with <see cref="AudioService.SetBusGain"/>. The first Bus is the master and every other Bus has a parent that comes before it.
/// </summary>
[UnstableApi]
public sealed class Mixer
{
    private readonly MixerBus[] _buses;
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);

    /// <summary>Creates a Mixer from its Buses, master first.</summary>
    /// <exception cref="ArgumentException">There are no Buses, the first is not a root, a parent or ducking index does not refer to an earlier or other Bus, or a name repeats.</exception>
    public Mixer(IEnumerable<MixerBus> buses)
    {
        ArgumentNullException.ThrowIfNull(buses);
        _buses = [.. buses];
        if (_buses.Length == 0)
        {
            throw new ArgumentException("A Mixer has at least its master Bus.", nameof(buses));
        }

        for (var i = 0; i < _buses.Length; i++)
        {
            var bus = _buses[i];
            if (bus is null)
            {
                throw new ArgumentException("A Bus is null.", nameof(buses));
            }

            if (i == 0 ? bus.Parent != -1 : bus.Parent < 0 || bus.Parent >= i)
            {
                throw new ArgumentException($"Bus '{bus.Name}': the master Bus has no parent and every other Bus has a parent that comes before it.", nameof(buses));
            }

            if (bus.DuckedBy >= _buses.Length || bus.DuckedBy == i)
            {
                throw new ArgumentException($"Bus '{bus.Name}' is ducked by a Bus that does not exist or by itself.", nameof(buses));
            }

            if (!_index.TryAdd(bus.Name, i))
            {
                throw new ArgumentException($"Two Buses are called '{bus.Name}'.", nameof(buses));
            }
        }
    }

    /// <summary>The Mixer a service uses until a Game sets one: only the master Bus, named <c>Master</c>.</summary>
    public static Mixer Default { get; } = new([new MixerBus("Master")]);

    /// <summary>The Buses, master first.</summary>
    public IReadOnlyList<MixerBus> Buses => _buses;

    /// <summary>The index of the Bus called <paramref name="name"/>, or -1.</summary>
    public int IndexOf(string name) => name is not null && _index.TryGetValue(name, out var index) ? index : -1;
}

/// <summary>The baked form of a <see cref="Mixer"/> (ADR 0025 leaves the byte layout to the implementation) and the Asset kind it is stored under.</summary>
[UnstableApi]
public static class MixerFormat
{
    /// <summary>The Asset kind a baked Mixer is stored under, which <see cref="MixerLoader"/> handles.</summary>
    public const string Kind = "audio-mixer";

    private static ReadOnlySpan<byte> Magic => "DNGEMIX1"u8;

    /// <summary>The baked bytes of <paramref name="mixer"/>: the magic <c>DNGEMIX1</c>, the Bus count (u16), then for each Bus its name (u8 length and UTF-8), parent (i16), gain (f32), muted (u8), ducking Bus (i16) and ducking factor (f32), little-endian.</summary>
    public static byte[] Encode(Mixer mixer)
    {
        ArgumentNullException.ThrowIfNull(mixer);
        var bytes = new List<byte>();
        bytes.AddRange(Magic.ToArray());
        Span<byte> scratch = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16LittleEndian(scratch, (ushort)mixer.Buses.Count);
        bytes.AddRange(scratch[..2].ToArray());
        foreach (var bus in mixer.Buses)
        {
            var name = Encoding.UTF8.GetBytes(bus.Name);
            if (name.Length > byte.MaxValue)
            {
                throw new ArgumentException($"Bus name '{bus.Name}' is longer than 255 bytes.", nameof(mixer));
            }

            bytes.Add((byte)name.Length);
            bytes.AddRange(name);
            BinaryPrimitives.WriteInt16LittleEndian(scratch, (short)bus.Parent);
            bytes.AddRange(scratch[..2].ToArray());
            BinaryPrimitives.WriteInt32LittleEndian(scratch, BitConverter.SingleToInt32Bits(bus.Gain));
            bytes.AddRange(scratch.ToArray());
            bytes.Add(bus.Muted ? (byte)1 : (byte)0);
            BinaryPrimitives.WriteInt16LittleEndian(scratch, (short)bus.DuckedBy);
            bytes.AddRange(scratch[..2].ToArray());
            BinaryPrimitives.WriteInt32LittleEndian(scratch, BitConverter.SingleToInt32Bits(bus.DuckGain));
            bytes.AddRange(scratch.ToArray());
        }

        return [.. bytes];
    }

    /// <summary>Reads a Mixer from baked bytes.</summary>
    /// <exception cref="AudioDecodeException">The bytes are not a baked Mixer, or describe an invalid one.</exception>
    public static Mixer Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < 10 || !data[..8].SequenceEqual(Magic))
        {
            throw new AudioDecodeException("The bytes are not a baked Mixer.");
        }

        var count = BinaryPrimitives.ReadUInt16LittleEndian(data[8..]);
        var at = 10;
        var buses = new List<MixerBus>(count);
        try
        {
            for (var i = 0; i < count; i++)
            {
                var length = data[at++];
                var name = Encoding.UTF8.GetString(data.Slice(at, length));
                at += length;
                var parent = BinaryPrimitives.ReadInt16LittleEndian(data[at..]);
                var gain = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(data[(at + 2)..]));
                var muted = data[at + 6] != 0;
                var duckedBy = BinaryPrimitives.ReadInt16LittleEndian(data[(at + 7)..]);
                var duckGain = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(data[(at + 9)..]));
                at += 13;
                buses.Add(new MixerBus(name, parent, gain, muted, duckedBy, duckGain));
            }

            return new Mixer(buses);
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException)
        {
            throw new AudioDecodeException("The baked Mixer is invalid: " + e.Message);
        }
    }
}

/// <summary>The runtime half of the Mixer Asset kind (ADR 0017): register it with <see cref="AssetService.RegisterLoader{T}"/> and a Mixer loads like any Asset.</summary>
[UnstableApi]
public sealed class MixerLoader : AssetLoader<Mixer>
{
    /// <inheritdoc />
    public override string Kind => MixerFormat.Kind;

    /// <inheritdoc />
    public override Mixer Decode(AssetDecodeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return MixerFormat.Decode(context.Data);
    }

    /// <inheritdoc />
    public override void Release(Mixer asset)
    {
    }
}

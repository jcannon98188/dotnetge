using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;
using DotNetGE.Assets;

namespace DotNetGE.Graphics;

/// <summary>The data of a baked <see cref="SkinAsset"/> was damaged or describes an invalid one.</summary>
[UnstableApi]
public sealed class SkinDataException : Exception
{
    /// <summary>Creates the exception.</summary>
    public SkinDataException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// The deformation data of a mesh as an Asset (ADR 0028, ADR 0023), kept beside its <see cref="MeshAsset"/> and in the same vertex order: for each vertex up to four joint influences (glTF <c>JOINTS_0</c> and
/// <c>WEIGHTS_0</c>) and, for each of up to <see cref="MaxMorphTargets"/> morph targets, a position delta and a normal delta. Either half may be empty. Immutable.
/// </summary>
[UnstableApi]
public sealed class SkinAsset
{
    /// <summary>The most morph targets a skin has.</summary>
    public const int MaxMorphTargets = MorphWeights.Capacity;

    /// <summary>The influences per vertex.</summary>
    public const int Influences = 4;

    private readonly ushort[] _joints;
    private readonly float[] _weights;
    private readonly float[] _positionDeltas;
    private readonly float[] _normalDeltas;
    private readonly ushort[] _usedJoints;
    private readonly Vector3[] _morphReach;

    /// <summary>Creates a skin.</summary>
    /// <param name="vertexCount">The number of vertices of the mesh.</param>
    /// <param name="joints">Four joint indices per vertex, or empty for no skinning.</param>
    /// <param name="weights">Four weights per vertex (each vertex's weights sum to one), or empty for no skinning.</param>
    /// <param name="morphTargetCount">How many morph targets the skin has, 0 to <see cref="MaxMorphTargets"/>.</param>
    /// <param name="positionDeltas">For each target, then each vertex, an x, y and z delta of the position, or empty for no morph targets.</param>
    /// <param name="normalDeltas">The same for normals, or empty to leave normals unmorphed.</param>
    /// <exception cref="ArgumentException">An array does not match the vertex and target counts.</exception>
    public SkinAsset(int vertexCount, ReadOnlySpan<ushort> joints, ReadOnlySpan<float> weights, int morphTargetCount = 0, ReadOnlySpan<float> positionDeltas = default, ReadOnlySpan<float> normalDeltas = default)
    {
        if (vertexCount < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(vertexCount), vertexCount, "A skin has at least one vertex.");
        }

        if (morphTargetCount < 0 || morphTargetCount > MaxMorphTargets)
        {
            throw new ArgumentOutOfRangeException(nameof(morphTargetCount), morphTargetCount, $"A skin has 0 to {MaxMorphTargets} morph targets.");
        }

        if (joints.Length != weights.Length || (joints.Length != 0 && joints.Length != vertexCount * Influences))
        {
            throw new ArgumentException($"Joints and weights are {Influences} per vertex ({vertexCount * Influences} each) or both empty, not {joints.Length} and {weights.Length}.");
        }

        var deltaCount = morphTargetCount * vertexCount * 3;
        if (positionDeltas.Length != deltaCount)
        {
            throw new ArgumentException($"{morphTargetCount} morph targets of {vertexCount} vertices need {deltaCount} position delta floats, not {positionDeltas.Length}.", nameof(positionDeltas));
        }

        if (normalDeltas.Length != 0 && normalDeltas.Length != deltaCount)
        {
            throw new ArgumentException($"Normal deltas are {deltaCount} floats or none, not {normalDeltas.Length}.", nameof(normalDeltas));
        }

        for (var i = 0; i < weights.Length; i++)
        {
            if (!float.IsFinite(weights[i]) || weights[i] < 0)
            {
                throw new ArgumentException("A joint weight is negative or not finite.", nameof(weights));
            }
        }

        for (var i = 0; i < positionDeltas.Length; i++)
        {
            if (!float.IsFinite(positionDeltas[i]))
            {
                throw new ArgumentException("A morph delta is not finite.", nameof(positionDeltas));
            }
        }

        VertexCount = vertexCount;
        MorphTargetCount = morphTargetCount;
        _joints = joints.ToArray();
        _weights = weights.ToArray();
        _positionDeltas = positionDeltas.ToArray();
        _normalDeltas = normalDeltas.ToArray();
        _usedJoints = FindUsedJoints(_joints, _weights);
        _morphReach = FindMorphReach(_positionDeltas, morphTargetCount, vertexCount);
    }

    private static ushort[] FindUsedJoints(ushort[] joints, float[] weights)
    {
        var used = new SortedSet<ushort>();
        for (var i = 0; i < joints.Length; i++)
        {
            if (weights[i] > 0)
            {
                used.Add(joints[i]);
            }
        }

        var result = new ushort[used.Count];
        used.CopyTo(result);
        return result;
    }

    private static Vector3[] FindMorphReach(float[] deltas, int targets, int vertexCount)
    {
        var reach = new Vector3[targets];
        for (var t = 0; t < targets; t++)
        {
            var max = Vector3.Zero;
            var start = t * vertexCount * 3;
            for (var v = 0; v < vertexCount; v++)
            {
                var at = start + (v * 3);
                max = Vector3.Max(max, new Vector3(Math.Abs(deltas[at]), Math.Abs(deltas[at + 1]), Math.Abs(deltas[at + 2])));
            }

            reach[t] = max;
        }

        return reach;
    }

    /// <summary>The number of vertices.</summary>
    public int VertexCount { get; }

    /// <summary>How many morph targets the skin has.</summary>
    public int MorphTargetCount { get; }

    /// <summary>True when vertices have joint influences.</summary>
    public bool HasJoints => _joints.Length != 0;

    /// <summary>True when the skin has morph normal deltas.</summary>
    public bool HasMorphNormals => _normalDeltas.Length != 0;

    /// <summary>Four joint indices per vertex.</summary>
    public ReadOnlySpan<ushort> Joints => _joints;

    /// <summary>Four weights per vertex.</summary>
    public ReadOnlySpan<float> Weights => _weights;

    /// <summary>The position deltas, target by target then vertex by vertex, three floats each.</summary>
    public ReadOnlySpan<float> PositionDeltas => _positionDeltas;

    /// <summary>The normal deltas, laid out as <see cref="PositionDeltas"/>, or empty.</summary>
    public ReadOnlySpan<float> NormalDeltas => _normalDeltas;

    /// <summary>The joints some vertex pulls on (a weight above zero), each once and in ascending order. A joint a vertex names with weight 0 is not one of them.</summary>
    public ReadOnlySpan<ushort> UsedJoints => _usedJoints;

    /// <summary>The farthest morph target <paramref name="target"/> moves any vertex along each axis, as a magnitude (never negative), so a mesh drawn with weight w stays within |w| times this of its bounds.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The index is not a target of the skin.</exception>
    public Vector3 MorphReach(int target)
    {
        if ((uint)target >= (uint)MorphTargetCount)
        {
            throw new ArgumentOutOfRangeException(nameof(target), target, $"The skin has {MorphTargetCount} morph targets.");
        }

        return _morphReach[target];
    }
}

/// <summary>
/// The baked form of a <see cref="SkinAsset"/> and the Asset kind it is stored under. The bytes are the magic <c>DNGESKN1</c>, the vertex count (i32), the morph target count (i32), a flags byte (1 joints, 2 morph
/// normals), then the joints (u16 each, four per vertex) and weights (f32 each) when present, then the position deltas and the normal deltas when present (f32 each), all little-endian.
/// </summary>
[UnstableApi]
public static class SkinFormat
{
    /// <summary>The Asset kind a baked skin is stored under, which <see cref="SkinLoader"/> handles.</summary>
    public const string Kind = "skin";

    private static ReadOnlySpan<byte> Magic => "DNGESKN1"u8;

    /// <summary>The baked bytes of <paramref name="skin"/>.</summary>
    public static byte[] Encode(SkinAsset skin)
    {
        ArgumentNullException.ThrowIfNull(skin);
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(Magic);
            writer.Write(skin.VertexCount);
            writer.Write(skin.MorphTargetCount);
            writer.Write((byte)((skin.HasJoints ? 1 : 0) | (skin.HasMorphNormals ? 2 : 0)));
            foreach (var joint in skin.Joints)
            {
                writer.Write(joint);
            }

            foreach (var weight in skin.Weights)
            {
                writer.Write(weight);
            }

            foreach (var delta in skin.PositionDeltas)
            {
                writer.Write(delta);
            }

            foreach (var delta in skin.NormalDeltas)
            {
                writer.Write(delta);
            }
        }

        return stream.ToArray();
    }

    /// <summary>Reads a skin from baked bytes.</summary>
    /// <exception cref="SkinDataException">The bytes are not a baked skin, or describe an invalid one.</exception>
    public static SkinAsset Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < Magic.Length + 9 || !data[..Magic.Length].SequenceEqual(Magic))
        {
            throw new SkinDataException("The bytes are not a baked skin.");
        }

        try
        {
            using var stream = new MemoryStream(data.ToArray());
            using var reader = new BinaryReader(stream, Encoding.UTF8);
            stream.Position = Magic.Length;
            var vertexCount = reader.ReadInt32();
            var targets = reader.ReadInt32();
            var flags = reader.ReadByte();
            if (vertexCount < 1 || targets < 0 || targets > SkinAsset.MaxMorphTargets)
            {
                throw new SkinDataException("The baked skin has an invalid vertex or morph target count.");
            }

            var remaining = (long)(stream.Length - stream.Position);
            var jointCount = (flags & 1) != 0 ? (long)vertexCount * SkinAsset.Influences : 0;
            var deltaCount = (long)targets * vertexCount * 3;
            var normalCount = (flags & 2) != 0 ? deltaCount : 0;
            if (jointCount * 6 + (deltaCount + normalCount) * 4 != remaining)
            {
                throw new SkinDataException("The baked skin's bytes do not match its counts.");
            }

            var joints = new ushort[jointCount];
            for (var i = 0; i < joints.Length; i++)
            {
                joints[i] = reader.ReadUInt16();
            }

            var weights = new float[jointCount];
            for (var i = 0; i < weights.Length; i++)
            {
                weights[i] = reader.ReadSingle();
            }

            var positions = new float[deltaCount];
            for (var i = 0; i < positions.Length; i++)
            {
                positions[i] = reader.ReadSingle();
            }

            var normals = new float[normalCount];
            for (var i = 0; i < normals.Length; i++)
            {
                normals[i] = reader.ReadSingle();
            }

            return new SkinAsset(vertexCount, joints, weights, targets, positions, normals);
        }
        catch (Exception e) when (e is ArgumentException or EndOfStreamException or IOException or OverflowException)
        {
            throw new SkinDataException("The baked skin is invalid: " + e.Message);
        }
    }
}

/// <summary>The runtime half of the skin Asset kind (ADR 0017): register it with <see cref="AssetService.RegisterLoader{T}"/> and a skin loads like any Asset.</summary>
[UnstableApi]
public sealed class SkinLoader : AssetLoader<SkinAsset>
{
    /// <inheritdoc />
    public override string Kind => SkinFormat.Kind;

    /// <inheritdoc />
    public override SkinAsset Decode(AssetDecodeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return SkinFormat.Decode(context.Data);
    }
}

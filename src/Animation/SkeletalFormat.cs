using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;
using DotNetGE.Assets;
using DotNetGE.Sampling;

namespace DotNetGE.Animation;

/// <summary>The data of a baked <see cref="Skeleton"/> or <see cref="AnimationClip"/> was damaged or describes an invalid one.</summary>
[UnstableApi]
public sealed class SkeletalDataException : Exception
{
    /// <summary>Creates the exception.</summary>
    public SkeletalDataException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// The baked form of a <see cref="Skeleton"/> (ADR 0028 leaves the byte layout to the implementation) and the Asset kind it is stored under. The bytes are the magic <c>DNGESKL1</c>, the joint count (i32), per joint its
/// name (u8-length-prefixed UTF-8 as <see cref="BinaryWriter"/> writes it), parent (i32), rest position (3 f32), rest rotation (4 f32), rest scale (3 f32) and inverse bind matrix (16 f32), the morph target count (i32)
/// and names, then the IK Chain count (i32) and per chain its name, solver (u8), joint count (i32) and joints (i32 each), limit count (i32) and limits (f32 each) and aim axis (3 f32), all little-endian.
/// </summary>
[UnstableApi]
public static class SkeletonFormat
{
    /// <summary>The Asset kind a baked Skeleton is stored under, which <see cref="SkeletonLoader"/> handles.</summary>
    public const string Kind = "skeleton";

    private static ReadOnlySpan<byte> Magic => "DNGESKL1"u8;

    /// <summary>The baked bytes of <paramref name="skeleton"/>.</summary>
    public static byte[] Encode(Skeleton skeleton)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(Magic);
            writer.Write(skeleton.JointCount);
            foreach (var joint in skeleton.Joints)
            {
                writer.Write(joint.Name);
                writer.Write(joint.Parent);
                Write(writer, joint.Position);
                writer.Write(joint.Rotation.X);
                writer.Write(joint.Rotation.Y);
                writer.Write(joint.Rotation.Z);
                writer.Write(joint.Rotation.W);
                Write(writer, joint.Scale);
                Write(writer, joint.InverseBind);
            }

            writer.Write(skeleton.MorphTargets.Length);
            foreach (var name in skeleton.MorphTargets)
            {
                writer.Write(name);
            }

            writer.Write(skeleton.IkChains.Length);
            foreach (var chain in skeleton.IkChains)
            {
                writer.Write(chain.Name);
                writer.Write((byte)chain.Solver);
                writer.Write(chain.Joints.Length);
                foreach (var joint in chain.Joints)
                {
                    writer.Write(joint);
                }

                writer.Write(chain.Limits.Length);
                foreach (var limit in chain.Limits)
                {
                    writer.Write(limit);
                }

                Write(writer, chain.AimAxis);
            }
        }

        return stream.ToArray();
    }

    /// <summary>Reads a skeleton from baked bytes.</summary>
    /// <exception cref="SkeletalDataException">The bytes are not a baked Skeleton, or describe an invalid one.</exception>
    public static Skeleton Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < Magic.Length + 4 || !data[..Magic.Length].SequenceEqual(Magic))
        {
            throw new SkeletalDataException("The bytes are not a baked Skeleton.");
        }

        try
        {
            using var stream = new MemoryStream(data.ToArray());
            using var reader = new BinaryReader(stream, Encoding.UTF8);
            stream.Position = Magic.Length;
            var count = Count(reader, stream, 1 + 4 + 40 + 64, "joint");
            var joints = new List<JointDefinition>(count);
            for (var i = 0; i < count; i++)
            {
                var name = reader.ReadString();
                var parent = reader.ReadInt32();
                var position = ReadVector(reader);
                var rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                var scale = ReadVector(reader);
                joints.Add(new JointDefinition(name, parent, position, rotation, scale, ReadMatrix(reader)));
            }

            var morphCount = Count(reader, stream, 1, "morph target");
            var morphs = new List<string>(morphCount);
            for (var i = 0; i < morphCount; i++)
            {
                morphs.Add(reader.ReadString());
            }

            var chainCount = Count(reader, stream, 1 + 1 + 4 + 4 + 12, "IK chain");
            var chains = new List<IkChain>(chainCount);
            for (var i = 0; i < chainCount; i++)
            {
                var name = reader.ReadString();
                var solver = (IkSolverKind)reader.ReadByte();
                var chainJoints = new int[Count(reader, stream, 4, "chain joint")];
                for (var j = 0; j < chainJoints.Length; j++)
                {
                    chainJoints[j] = reader.ReadInt32();
                }

                var limits = new float[Count(reader, stream, 4, "chain limit")];
                for (var j = 0; j < limits.Length; j++)
                {
                    limits[j] = reader.ReadSingle();
                }

                chains.Add(new IkChain(name, solver, chainJoints, limits, ReadVector(reader)));
            }

            return new Skeleton(joints, morphs, chains);
        }
        catch (Exception e) when (e is ArgumentException or EndOfStreamException or IOException or OverflowException)
        {
            throw new SkeletalDataException("The baked Skeleton is invalid: " + e.Message);
        }
    }

    internal static int Count(BinaryReader reader, Stream stream, int minimumBytesEach, string what)
    {
        var count = reader.ReadInt32();
        if (count < 0 || (long)count * minimumBytesEach > stream.Length - stream.Position)
        {
            throw new SkeletalDataException($"The baked data has a {what} count its bytes cannot hold.");
        }

        return count;
    }

    private static void Write(BinaryWriter writer, Vector3 v)
    {
        writer.Write(v.X);
        writer.Write(v.Y);
        writer.Write(v.Z);
    }

    private static void Write(BinaryWriter writer, Matrix4x4 m)
    {
        writer.Write(m.M11);
        writer.Write(m.M12);
        writer.Write(m.M13);
        writer.Write(m.M14);
        writer.Write(m.M21);
        writer.Write(m.M22);
        writer.Write(m.M23);
        writer.Write(m.M24);
        writer.Write(m.M31);
        writer.Write(m.M32);
        writer.Write(m.M33);
        writer.Write(m.M34);
        writer.Write(m.M41);
        writer.Write(m.M42);
        writer.Write(m.M43);
        writer.Write(m.M44);
    }

    private static Vector3 ReadVector(BinaryReader reader) => new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    private static Matrix4x4 ReadMatrix(BinaryReader reader) => new(
        reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(),
        reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(),
        reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(),
        reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
}

/// <summary>The runtime half of the Skeleton Asset kind (ADR 0017): register it with <see cref="AssetService.RegisterLoader{T}"/> and a skeleton loads like any Asset.</summary>
[UnstableApi]
public sealed class SkeletonLoader : AssetLoader<Skeleton>
{
    /// <inheritdoc />
    public override string Kind => SkeletonFormat.Kind;

    /// <inheritdoc />
    public override Skeleton Decode(AssetDecodeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return SkeletonFormat.Decode(context.Data);
    }
}

/// <summary>
/// The baked form of an <see cref="AnimationClip"/> and the Asset kind it is stored under. The bytes are the magic <c>DNGEACL1</c>, the loop flag (u8), the joint track count (i32), per joint track its joint hash
/// (u64) and its position, rotation and scale tracks (each a presence byte then the track), the morph track count (i32) and per morph track its target hash (u64) and track, and, only for a clip that has root
/// motion, a byte 1 and the root position and rotation tracks (each a presence byte then the track). A track is its interpolation (u8), its
/// components (i32), its key count (i32), its key times (f32 each) and its values (f32 each, three groups per key for a cubic spline), all little-endian.
/// </summary>
[UnstableApi]
public static class AnimationClipFormat
{
    /// <summary>The Asset kind a baked Animation Clip is stored under, which <see cref="AnimationClipLoader"/> handles.</summary>
    public const string Kind = "animation-clip";

    private static ReadOnlySpan<byte> Magic => "DNGEACL1"u8;

    /// <summary>The baked bytes of <paramref name="clip"/>.</summary>
    public static byte[] Encode(AnimationClip clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(Magic);
            writer.Write(clip.Loops ? (byte)1 : (byte)0);
            writer.Write(clip.JointTracks.Length);
            foreach (var joint in clip.JointTracks)
            {
                writer.Write(joint.Joint);
                WriteOptional(writer, joint.Position);
                WriteOptional(writer, joint.Rotation);
                WriteOptional(writer, joint.Scale);
            }

            writer.Write(clip.MorphTracks.Length);
            foreach (var morph in clip.MorphTracks)
            {
                writer.Write(morph.Target);
                WriteTrack(writer, morph.Weights);
            }

            // Root motion follows the morph tracks, and only a clip that has some writes it, so a clip without is the bytes it always was.
            if (clip.HasRootMotion)
            {
                writer.Write((byte)1);
                WriteOptional(writer, clip.RootPosition);
                WriteOptional(writer, clip.RootRotation);
            }
        }

        return stream.ToArray();
    }

    /// <summary>Reads a clip from baked bytes.</summary>
    /// <exception cref="SkeletalDataException">The bytes are not a baked Animation Clip, or describe an invalid one.</exception>
    public static AnimationClip Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < Magic.Length + 9 || !data[..Magic.Length].SequenceEqual(Magic))
        {
            throw new SkeletalDataException("The bytes are not a baked Animation Clip.");
        }

        try
        {
            using var stream = new MemoryStream(data.ToArray());
            using var reader = new BinaryReader(stream, Encoding.UTF8);
            stream.Position = Magic.Length;
            var loops = reader.ReadByte() != 0;
            var jointCount = SkeletonFormat.Count(reader, stream, 11, "joint track");
            var joints = new List<JointTrack>(jointCount);
            for (var i = 0; i < jointCount; i++)
            {
                var joint = reader.ReadUInt64();
                joints.Add(new JointTrack(joint, ReadOptional(reader, stream), ReadOptional(reader, stream), ReadOptional(reader, stream)));
            }

            var morphCount = SkeletonFormat.Count(reader, stream, 17, "morph track");
            var morphs = new List<MorphTrack>(morphCount);
            for (var i = 0; i < morphCount; i++)
            {
                var target = reader.ReadUInt64();
                morphs.Add(new MorphTrack(target, ReadTrack(reader, stream)));
            }

            KeyframeTrack? rootPosition = null;
            KeyframeTrack? rootRotation = null;
            if (stream.Position < stream.Length)
            {
                if (reader.ReadByte() != 1)
                {
                    throw new SkeletalDataException("The baked Animation Clip has something after its morph tracks that is not root motion.");
                }

                rootPosition = ReadOptional(reader, stream);
                rootRotation = ReadOptional(reader, stream);
                if (stream.Position != stream.Length)
                {
                    throw new SkeletalDataException("The baked Animation Clip has bytes after its root motion.");
                }
            }

            return new AnimationClip(joints, morphs, loops, rootPosition, rootRotation);
        }
        catch (Exception e) when (e is ArgumentException or EndOfStreamException or IOException or OverflowException)
        {
            throw new SkeletalDataException("The baked Animation Clip is invalid: " + e.Message);
        }
    }

    private static void WriteOptional(BinaryWriter writer, KeyframeTrack? track)
    {
        writer.Write(track is null ? (byte)0 : (byte)1);
        if (track is not null)
        {
            WriteTrack(writer, track);
        }
    }

    private static void WriteTrack(BinaryWriter writer, KeyframeTrack track)
    {
        writer.Write((byte)track.Interpolation);
        writer.Write(track.Components);
        writer.Write(track.Count);
        foreach (var time in track.Times)
        {
            writer.Write(time);
        }

        foreach (var value in track.Values)
        {
            writer.Write(value);
        }
    }

    private static KeyframeTrack? ReadOptional(BinaryReader reader, Stream stream) => reader.ReadByte() == 0 ? null : ReadTrack(reader, stream);

    private static KeyframeTrack ReadTrack(BinaryReader reader, Stream stream)
    {
        var interpolation = (Interpolation)reader.ReadByte();
        var components = reader.ReadInt32();
        if (components < 1 || components > KeyframeTrack.MaxComponents)
        {
            throw new SkeletalDataException("The baked Animation Clip has a track with an invalid component count.");
        }

        var count = SkeletonFormat.Count(reader, stream, 4 * (1 + components), "key");
        var times = new float[count];
        for (var i = 0; i < count; i++)
        {
            times[i] = reader.ReadSingle();
        }

        var valueCount = checked(count * components * (interpolation == Interpolation.CubicSpline ? 3 : 1));
        if ((long)valueCount * 4 > stream.Length - stream.Position)
        {
            throw new SkeletalDataException("The baked Animation Clip has a track whose values its bytes cannot hold.");
        }

        var values = new float[valueCount];
        for (var i = 0; i < valueCount; i++)
        {
            values[i] = reader.ReadSingle();
        }

        return new KeyframeTrack(times, values, components, interpolation, isRotation: components == 4);
    }
}

/// <summary>The runtime half of the Animation Clip Asset kind (ADR 0017): register it with <see cref="AssetService.RegisterLoader{T}"/> and a clip loads like any Asset.</summary>
[UnstableApi]
public sealed class AnimationClipLoader : AssetLoader<AnimationClip>
{
    /// <inheritdoc />
    public override string Kind => AnimationClipFormat.Kind;

    /// <inheritdoc />
    public override AnimationClip Decode(AssetDecodeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return AnimationClipFormat.Decode(context.Data);
    }
}

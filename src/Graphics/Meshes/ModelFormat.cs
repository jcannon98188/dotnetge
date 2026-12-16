using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DotNetGE.Graphics;

// The byte format of the baked <c>model</c> Asset kind (ADR 0023): the placed meshes of a glTF scene. The baker (tools/Content.Build) writes it and the runtime loader reads it, from this one
// file: Content.Build links it into its own assembly as internal types, so it uses nothing newer than netstandard2.0. Little-endian throughout.

/// <summary>One mesh a model places: the mesh's Asset Id and where the model's scene puts it.</summary>
internal sealed class ModelInstanceData
{
    public ModelInstanceData(ulong mesh, float[] world)
    {
        Mesh = mesh;
        World = world;
    }

    /// <summary>The Asset Id of the mesh.</summary>
    public ulong Mesh { get; }

    /// <summary>The 16 floats of the world matrix in the engine's row-vector order (<c>M11</c> to <c>M44</c>): the node's scene transform, with Y up.</summary>
    public float[] World { get; }
}

/// <summary>The contents of a baked <c>model</c> Asset.</summary>
internal sealed class ModelData
{
    public ModelData(IReadOnlyList<ModelInstanceData> instances)
    {
        Instances = instances;
    }

    public IReadOnlyList<ModelInstanceData> Instances { get; }
}

/// <summary>The bytes of a <c>model</c> Asset: <c>DNMD</c>, a u16 version (1), a u32 instance count, then per instance the u64 Asset Id of the mesh and the 16 f32 of its world matrix.</summary>
internal static class ModelFormat
{
    public const int Version = 1;

    public static byte[] Write(ModelData model)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, new UTF8Encoding(false));
        writer.Write((byte)'D');
        writer.Write((byte)'N');
        writer.Write((byte)'M');
        writer.Write((byte)'D');
        writer.Write((ushort)Version);
        writer.Write((uint)model.Instances.Count);
        foreach (var instance in model.Instances)
        {
            writer.Write(instance.Mesh);
            foreach (var value in instance.World)
            {
                writer.Write(value);
            }
        }

        writer.Flush();
        return stream.ToArray();
    }

    public static ModelData Read(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes, false);
            using var reader = new BinaryReader(stream, new UTF8Encoding(false));
            if (reader.ReadByte() != 'D' || reader.ReadByte() != 'N' || reader.ReadByte() != 'M' || reader.ReadByte() != 'D')
            {
                throw new InvalidDataException("The bytes are not a baked model: the DNMD header is missing.");
            }

            var version = reader.ReadUInt16();
            if (version != Version)
            {
                throw new InvalidDataException("The model is version " + version + "; this reader reads version " + Version + ".");
            }

            var count = reader.ReadUInt32();
            if (count > (bytes.Length - 10) / 72)
            {
                throw new InvalidDataException("The model claims " + count + " instances, which do not fit in its bytes.");
            }

            var instances = new List<ModelInstanceData>((int)count);
            for (var i = 0; i < count; i++)
            {
                var mesh = reader.ReadUInt64();
                var world = new float[16];
                for (var c = 0; c < world.Length; c++)
                {
                    world[c] = reader.ReadSingle();
                }

                instances.Add(new ModelInstanceData(mesh, world));
            }

            return new ModelData(instances);
        }
        catch (EndOfStreamException)
        {
            throw new InvalidDataException("The model bytes are cut short.");
        }
    }
}

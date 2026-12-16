using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DotNetGE.Graphics;

// The byte format of the baked <c>mesh</c> Asset kind (ADR 0023). The baker (tools/Content.Build) writes it and the runtime loader reads it, from this one file: Content.Build links it
// into its own assembly as internal types, so it uses nothing newer than netstandard2.0. Little-endian throughout.

/// <summary>The layout of one baked vertex: interleaved, in formats WebGPU names (ADR 0023), 48 bytes.</summary>
internal static class MeshVertexLayout
{
    /// <summary>The bytes of one vertex.</summary>
    public const int Stride = 48;

    /// <summary>The position, three 32-bit floats.</summary>
    public const int PositionOffset = 0;

    /// <summary>The unit normal, three 32-bit floats.</summary>
    public const int NormalOffset = 12;

    /// <summary>The first texture coordinate set, two 32-bit floats; V grows downward like an image's rows.</summary>
    public const int UvOffset = 24;

    /// <summary>The tangent, four 32-bit floats: the unit direction of increasing U, and the sign (+1 or -1) that gives the bitangent as <c>cross(normal, tangent) * w</c>.</summary>
    public const int TangentOffset = 32;
}

/// <summary>One range of a mesh's indices that is drawn with one material.</summary>
internal sealed class MeshSubmeshData
{
    public MeshSubmeshData(int firstIndex, int indexCount, ulong material)
    {
        FirstIndex = firstIndex;
        IndexCount = indexCount;
        Material = material;
    }

    /// <summary>The index of the first index of the range.</summary>
    public int FirstIndex { get; }

    /// <summary>How many indices the range has, a multiple of three.</summary>
    public int IndexCount { get; }

    /// <summary>The Asset Id of the material, or 0 for the default material.</summary>
    public ulong Material { get; }
}

/// <summary>The contents of a baked <c>mesh</c> Asset.</summary>
internal sealed class MeshData
{
    public MeshData(int vertexCount, byte[] vertices, bool wideIndices, byte[] indices, float[] bounds, IReadOnlyList<MeshSubmeshData> submeshes)
    {
        VertexCount = vertexCount;
        Vertices = vertices;
        WideIndices = wideIndices;
        Indices = indices;
        Bounds = bounds;
        Submeshes = submeshes;
    }

    public int VertexCount { get; }

    /// <summary><see cref="VertexCount"/> vertices of <see cref="MeshVertexLayout.Stride"/> bytes.</summary>
    public byte[] Vertices { get; }

    /// <summary>True when each index is 32 bits, false when it is 16.</summary>
    public bool WideIndices { get; }

    public byte[] Indices { get; }

    /// <summary>The axis-aligned box of the positions: minimum x, y, z, then maximum x, y, z.</summary>
    public float[] Bounds { get; }

    public IReadOnlyList<MeshSubmeshData> Submeshes { get; }

    /// <summary>How many indices there are.</summary>
    public int IndexCount => Indices.Length / (WideIndices ? 4 : 2);
}

/// <summary>
/// The bytes of a <c>mesh</c> Asset: <c>DNMS</c>, a u16 version (1), a u8 flags (bit 0: 32-bit indices), the u32 vertex count, the u32 index count, the u32 submesh count, the bounds as
/// six f32 (minimum then maximum), then per submesh the u32 first index, the u32 index count and the u64 Asset Id of its material (0 for none); then the vertices and the indices.
/// </summary>
internal static class MeshFormat
{
    public const int Version = 1;

    public static byte[] Write(MeshData mesh)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, new UTF8Encoding(false));
        writer.Write((byte)'D');
        writer.Write((byte)'N');
        writer.Write((byte)'M');
        writer.Write((byte)'S');
        writer.Write((ushort)Version);
        writer.Write((byte)(mesh.WideIndices ? 1 : 0));
        writer.Write((uint)mesh.VertexCount);
        writer.Write((uint)mesh.IndexCount);
        writer.Write((uint)mesh.Submeshes.Count);
        foreach (var value in mesh.Bounds)
        {
            writer.Write(value);
        }

        foreach (var submesh in mesh.Submeshes)
        {
            writer.Write((uint)submesh.FirstIndex);
            writer.Write((uint)submesh.IndexCount);
            writer.Write(submesh.Material);
        }

        writer.Write(mesh.Vertices);
        writer.Write(mesh.Indices);
        writer.Flush();
        return stream.ToArray();
    }

    public static MeshData Read(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes, false);
            using var reader = new BinaryReader(stream, new UTF8Encoding(false));
            if (reader.ReadByte() != 'D' || reader.ReadByte() != 'N' || reader.ReadByte() != 'M' || reader.ReadByte() != 'S')
            {
                throw new InvalidDataException("The bytes are not a baked mesh: the DNMS header is missing.");
            }

            var version = reader.ReadUInt16();
            if (version != Version)
            {
                throw new InvalidDataException("The mesh is version " + version + "; this reader reads version " + Version + ".");
            }

            var wide = (reader.ReadByte() & 1) != 0;
            var vertexCount = reader.ReadUInt32();
            var indexCount = reader.ReadUInt32();
            var submeshCount = reader.ReadUInt32();
            if (vertexCount == 0 || vertexCount > bytes.Length / MeshVertexLayout.Stride || indexCount > bytes.Length / 2 || indexCount % 3 != 0 || submeshCount > bytes.Length / 16)
            {
                throw new InvalidDataException("The mesh claims " + vertexCount + " vertices, " + indexCount + " indices and " + submeshCount + " submeshes, which the bytes cannot hold.");
            }

            var bounds = new float[6];
            for (var i = 0; i < bounds.Length; i++)
            {
                bounds[i] = reader.ReadSingle();
            }

            var submeshes = new List<MeshSubmeshData>((int)submeshCount);
            for (var i = 0; i < submeshCount; i++)
            {
                var first = reader.ReadUInt32();
                var count = reader.ReadUInt32();
                var material = reader.ReadUInt64();
                if (count % 3 != 0 || (ulong)first + count > indexCount)
                {
                    throw new InvalidDataException("The submesh " + i + " covers indices " + first + " to " + ((ulong)first + count) + " of " + indexCount + ".");
                }

                submeshes.Add(new MeshSubmeshData((int)first, (int)count, material));
            }

            var vertices = ReadExactly(reader, (int)vertexCount * MeshVertexLayout.Stride);
            var indices = ReadExactly(reader, (int)indexCount * (wide ? 4 : 2));
            return new MeshData((int)vertexCount, vertices, wide, indices, bounds, submeshes);
        }
        catch (EndOfStreamException)
        {
            throw new InvalidDataException("The mesh bytes are cut short.");
        }
    }

    private static byte[] ReadExactly(BinaryReader reader, int length)
    {
        var bytes = reader.ReadBytes(length);
        if (bytes.Length != length)
        {
            throw new EndOfStreamException();
        }

        return bytes;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Graphics;

namespace DotNetGE.Content.Build;

/// <summary>
/// Builds the baked vertices and indices of one glTF mesh (ADR 0023): every primitive is read, given flat normals when it has none and tangents when it has none, and the primitives are laid end to end
/// in one vertex buffer and one index buffer, a submesh for each. Indices are 16-bit unless the mesh has more than 65535 vertices.
/// </summary>
internal static class GltfMeshBuilder
{
    private const int FloatsPerVertex = 12;

    public static MeshData Build(GltfDocument document, int meshIndex)
    {
        var name = document.Meshes[meshIndex];
        var primitives = Js.Arr(document.MeshList[meshIndex], "primitives");
        if (primitives.Count == 0)
        {
            throw new GltfException("The mesh '" + name + "' of '" + document.Path + "' has no primitives.");
        }

        var built = new List<Primitive>();
        var total = 0;
        foreach (var primitive in primitives)
        {
            var item = ReadPrimitive(document, primitive, name);
            built.Add(item);
            total += item.Count;
        }

        var wide = total > 65535;
        var vertices = new float[total * FloatsPerVertex];
        var indices = new byte[built.Sum(p => p.Indices.Length) * (wide ? 4 : 2)];
        var submeshes = new List<MeshSubmeshData>();
        var bounds = new[] { float.MaxValue, float.MaxValue, float.MaxValue, float.MinValue, float.MinValue, float.MinValue };
        var vertexBase = 0;
        var indexBase = 0;
        foreach (var item in built)
        {
            for (var v = 0; v < item.Count; v++)
            {
                var at = (vertexBase + v) * FloatsPerVertex;
                for (var c = 0; c < 3; c++)
                {
                    var p = item.Position[(v * 3) + c];
                    vertices[at + c] = p;
                    vertices[at + 3 + c] = item.Normal[(v * 3) + c];
                    bounds[c] = Math.Min(bounds[c], p);
                    bounds[3 + c] = Math.Max(bounds[3 + c], p);
                }

                vertices[at + 6] = item.Uv[v * 2];
                vertices[at + 7] = item.Uv[(v * 2) + 1];
                for (var c = 0; c < 4; c++)
                {
                    vertices[at + 8 + c] = item.Tangent[(v * 4) + c];
                }
            }

            foreach (var index in item.Indices)
            {
                var value = (uint)(vertexBase + (int)index);
                if (wide)
                {
                    var bytes = BitConverter.GetBytes(value);
                    Array.Copy(bytes, 0, indices, indexBase * 4, 4);
                }
                else
                {
                    var bytes = BitConverter.GetBytes((ushort)value);
                    Array.Copy(bytes, 0, indices, indexBase * 2, 2);
                }

                indexBase++;
            }

            submeshes.Add(new MeshSubmeshData(indexBase - item.Indices.Length, item.Indices.Length, item.Material));
            vertexBase += item.Count;
        }

        var vertexBytes = new byte[vertices.Length * 4];
        Buffer.BlockCopy(vertices, 0, vertexBytes, 0, vertexBytes.Length);
        return new MeshData(total, vertexBytes, wide, indices, bounds, submeshes);
    }

    /// <summary>
    /// For each vertex <see cref="Build"/> bakes from <paramref name="primitive"/>, the vertex of the file it came from: the same vertex when the primitive has normals, and, when it has none and is flat shaded,
    /// the vertex each triangle corner names. A skin lays its per-vertex data out the way this says so it stays in step with the mesh next to it.
    /// </summary>
    public static int[] VertexSources(GltfDocument document, object? primitive, string meshName)
    {
        document.CheckPrimitive(primitive, meshName);
        var attributes = Js.Obj(primitive, "attributes")!;
        var count = document.Accessor(Js.Int(attributes, "POSITION")!.Value, 3, "POSITION of the mesh '" + meshName + "'").Count;
        if (Js.Int(attributes, "NORMAL") is not null)
        {
            var identity = new int[count];
            for (var i = 0; i < identity.Length; i++)
            {
                identity[i] = i;
            }

            return identity;
        }

        var indexAccessor = Js.Int(primitive, "indices");
        if (indexAccessor is null)
        {
            var sequential = new int[count];
            for (var i = 0; i < sequential.Length; i++)
            {
                sequential[i] = i;
            }

            return sequential;
        }

        var indices = GltfDocument.ReadIndices(document.Accessor(indexAccessor.Value, 1, "indices of the mesh '" + meshName + "'"), document.Path);
        var corners = new int[indices.Length];
        for (var i = 0; i < corners.Length; i++)
        {
            corners[i] = (int)indices[i];
        }

        return corners;
    }

    private sealed class Primitive
    {
        public int Count;
        public float[] Position = new float[0];
        public float[] Normal = new float[0];
        public float[] Uv = new float[0];
        public float[] Tangent = new float[0];
        public uint[] Indices = new uint[0];
        public ulong Material;
    }

    private static Primitive ReadPrimitive(GltfDocument document, object? primitive, string meshName)
    {
        document.CheckPrimitive(primitive, meshName);
        var attributes = Js.Obj(primitive, "attributes")!;
        var path = document.Path;

        var position = Read(document, attributes, "POSITION", 3, meshName);
        var count = position!.Length / 3;
        var normal = Read(document, attributes, "NORMAL", 3, meshName);
        var uv = Read(document, attributes, "TEXCOORD_0", 2, meshName);
        var tangent = Read(document, attributes, "TANGENT", 4, meshName);
        foreach (var pair in new[] { Tuple.Create(normal, 3, "NORMAL"), Tuple.Create(uv, 2, "TEXCOORD_0"), Tuple.Create(tangent, 4, "TANGENT") })
        {
            if (pair.Item1 is not null && pair.Item1.Length / pair.Item2 != count)
            {
                throw new GltfException("The mesh '" + meshName + "' of '" + path + "' has " + count + " positions and " + (pair.Item1.Length / pair.Item2) + " " + pair.Item3 + " values; they must match.");
            }
        }

        uint[] indices;
        var indexAccessor = Js.Int(primitive, "indices");
        if (indexAccessor is null)
        {
            indices = new uint[count];
            for (var i = 0; i < indices.Length; i++)
            {
                indices[i] = (uint)i;
            }
        }
        else
        {
            indices = GltfDocument.ReadIndices(document.Accessor(indexAccessor.Value, 1, "indices of the mesh '" + meshName + "'"), path);
        }

        if (indices.Length % 3 != 0)
        {
            throw new GltfException("The mesh '" + meshName + "' of '" + path + "' has " + indices.Length + " indices, which is not a whole number of triangles.");
        }

        foreach (var index in indices)
        {
            if (index >= count)
            {
                throw new GltfException("The mesh '" + meshName + "' of '" + path + "' has an index " + index + " where there are " + count + " vertices.");
            }
        }

        ulong material = 0;
        var materialIndex = Js.Int(primitive, "material");
        if (materialIndex is not null)
        {
            if (materialIndex.Value >= document.Materials.Count)
            {
                throw new GltfException("The mesh '" + meshName + "' of '" + path + "' uses material " + materialIndex.Value + " and the model has " + document.Materials.Count + ".");
            }

            material = document.MaterialId(materialIndex.Value);
        }

        var result = new Primitive { Material = material };
        if (normal is null)
        {
            // No normals: the surface is flat shaded, so every triangle gets its own three vertices and one face normal.
            var corners = indices.Length;
            var flatPosition = new float[corners * 3];
            var flatNormal = new float[corners * 3];
            var flatUv = new float[corners * 2];
            var flatTangent = tangent is null ? null : new float[corners * 4];
            for (var i = 0; i < corners; i++)
            {
                var source = (int)indices[i];
                Array.Copy(position, source * 3, flatPosition, i * 3, 3);
                if (uv is not null)
                {
                    Array.Copy(uv, source * 2, flatUv, i * 2, 2);
                }

                if (flatTangent is not null)
                {
                    Array.Copy(tangent!, source * 4, flatTangent, i * 4, 4);
                }
            }

            for (var t = 0; t < corners; t += 3)
            {
                var face = FaceNormal(flatPosition, t);
                for (var k = 0; k < 3; k++)
                {
                    flatNormal[((t + k) * 3) + 0] = face[0];
                    flatNormal[((t + k) * 3) + 1] = face[1];
                    flatNormal[((t + k) * 3) + 2] = face[2];
                }
            }

            var sequential = new uint[corners];
            for (var i = 0; i < corners; i++)
            {
                sequential[i] = (uint)i;
            }

            result.Count = corners;
            result.Position = flatPosition;
            result.Normal = flatNormal;
            result.Uv = flatUv;
            result.Tangent = flatTangent ?? Tangents(flatPosition, flatNormal, flatUv, sequential);
            result.Indices = sequential;
        }
        else
        {
            var unit = new float[normal.Length];
            for (var v = 0; v < count; v++)
            {
                var n = Normalize(normal[v * 3], normal[(v * 3) + 1], normal[(v * 3) + 2], 0, 0, 1);
                unit[v * 3] = n[0];
                unit[(v * 3) + 1] = n[1];
                unit[(v * 3) + 2] = n[2];
            }

            var uvs = uv ?? new float[count * 2];
            result.Count = count;
            result.Position = position;
            result.Normal = unit;
            result.Uv = uvs;
            result.Tangent = tangent ?? Tangents(position, unit, uvs, indices);
            result.Indices = indices;
        }

        return result;
    }

    private static float[]? Read(GltfDocument document, Dictionary<string, object?> attributes, string name, int components, string meshName)
    {
        var accessor = Js.Int(attributes, name);
        if (accessor is null)
        {
            return null;
        }

        var what = name + " of the mesh '" + meshName + "'";
        return GltfDocument.ReadFloats(document.Accessor(accessor.Value, components, what), what, document.Path);
    }

    /// <summary>The unit normal of the triangle whose corners start at <paramref name="corner"/>, by the right-hand rule; (0, 0, 1) for a triangle with no area.</summary>
    private static float[] FaceNormal(float[] position, int corner)
    {
        var a = corner * 3;
        var b = a + 3;
        var c = a + 6;
        var e1x = position[b] - position[a];
        var e1y = position[b + 1] - position[a + 1];
        var e1z = position[b + 2] - position[a + 2];
        var e2x = position[c] - position[a];
        var e2y = position[c + 1] - position[a + 1];
        var e2z = position[c + 2] - position[a + 2];
        return Normalize((e1y * e2z) - (e1z * e2y), (e1z * e2x) - (e1x * e2z), (e1x * e2y) - (e1y * e2x), 0, 0, 1);
    }

    private static float[] Normalize(float x, float y, float z, float fallbackX, float fallbackY, float fallbackZ)
    {
        var length = Math.Sqrt(((double)x * x) + ((double)y * y) + ((double)z * z));
        if (length < 1e-20 || double.IsNaN(length) || double.IsInfinity(length))
        {
            return new[] { fallbackX, fallbackY, fallbackZ };
        }

        return new[] { (float)(x / length), (float)(y / length), (float)(z / length) };
    }

    /// <summary>
    /// Tangents from the texture coordinates: the direction of increasing U in each triangle, summed over the triangles that share a vertex, made perpendicular to the normal; the sign is the side the
    /// bitangent lies on. The bitangent a normal map's green channel follows points up the image, toward decreasing V. A vertex no triangle gives a direction (no texture coordinates, or a degenerate
    /// mapping) gets any unit direction across its normal and the sign +1.
    /// </summary>
    private static float[] Tangents(float[] position, float[] normal, float[] uv, uint[] indices)
    {
        var count = position.Length / 3;
        var tangent = new double[count * 3];
        var bitangent = new double[count * 3];
        for (var t = 0; t < indices.Length; t += 3)
        {
            var i0 = (int)indices[t];
            var i1 = (int)indices[t + 1];
            var i2 = (int)indices[t + 2];
            var e1 = new double[] { position[i1 * 3] - position[i0 * 3], position[(i1 * 3) + 1] - position[(i0 * 3) + 1], position[(i1 * 3) + 2] - position[(i0 * 3) + 2] };
            var e2 = new double[] { position[i2 * 3] - position[i0 * 3], position[(i2 * 3) + 1] - position[(i0 * 3) + 1], position[(i2 * 3) + 2] - position[(i0 * 3) + 2] };
            double du1 = uv[i1 * 2] - uv[i0 * 2];
            double dv1 = uv[(i1 * 2) + 1] - uv[(i0 * 2) + 1];
            double du2 = uv[i2 * 2] - uv[i0 * 2];
            double dv2 = uv[(i2 * 2) + 1] - uv[(i0 * 2) + 1];
            var determinant = (du1 * dv2) - (du2 * dv1);
            if (Math.Abs(determinant) < 1e-20)
            {
                continue;
            }

            var r = 1 / determinant;
            for (var c = 0; c < 3; c++)
            {
                var dpdu = ((e1[c] * dv2) - (e2[c] * dv1)) * r;
                var dpdv = ((e2[c] * du1) - (e1[c] * du2)) * r;
                foreach (var vertex in new[] { i0, i1, i2 })
                {
                    tangent[(vertex * 3) + c] += dpdu;
                    bitangent[(vertex * 3) + c] -= dpdv;
                }
            }
        }

        var result = new float[count * 4];
        for (var v = 0; v < count; v++)
        {
            double nx = normal[v * 3];
            double ny = normal[(v * 3) + 1];
            double nz = normal[(v * 3) + 2];
            var tx = tangent[v * 3];
            var ty = tangent[(v * 3) + 1];
            var tz = tangent[(v * 3) + 2];
            var along = (nx * tx) + (ny * ty) + (nz * tz);
            tx -= nx * along;
            ty -= ny * along;
            tz -= nz * along;
            var length = Math.Sqrt((tx * tx) + (ty * ty) + (tz * tz));
            double sign = 1;
            if (length < 1e-12)
            {
                // Any direction across the normal: the axis it leans on least, made perpendicular.
                var rx = Math.Abs(nx) < 0.9 ? 1.0 : 0.0;
                var ry = Math.Abs(nx) < 0.9 ? 0.0 : 1.0;
                var dot = (nx * rx) + (ny * ry);
                tx = rx - (nx * dot);
                ty = ry - (ny * dot);
                tz = -(nz * dot);
                length = Math.Sqrt((tx * tx) + (ty * ty) + (tz * tz));
            }
            else
            {
                var cx = (ny * tz) - (nz * ty);
                var cy = (nz * tx) - (nx * tz);
                var cz = (nx * ty) - (ny * tx);
                sign = ((cx * bitangent[v * 3]) + (cy * bitangent[(v * 3) + 1]) + (cz * bitangent[(v * 3) + 2])) < 0 ? -1 : 1;
            }

            result[v * 4] = (float)(tx / length);
            result[(v * 4) + 1] = (float)(ty / length);
            result[(v * 4) + 2] = (float)(tz / length);
            result[(v * 4) + 3] = (float)sign;
        }

        return result;
    }
}

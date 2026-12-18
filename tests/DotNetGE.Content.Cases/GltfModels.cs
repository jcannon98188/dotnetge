using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DotNetGE.Content.Cases;

/// <summary>One animation channel for <see cref="GltfBuilder.Animation"/>: the node and path it drives, the sampler's interpolation (<c>LINEAR</c>, <c>STEP</c> or <c>CUBICSPLINE</c>), its key times and its output values (three groups per key for a cubic spline).</summary>
internal readonly record struct GltfChannel(int Node, string Path, string Interpolation, float[] Times, float[] Values);

/// <summary>
/// Small glTF 2.0 models written by hand for the importer's Cases and for the renderer's: a builder that lays buffers out and writes the JSON, as a <c>.gltf</c> with its buffer inline
/// (a base64 data URI) or as a <c>.glb</c>. The Graphics, Renderer3D and image Cases compile this file in too.
/// </summary>
internal sealed class GltfBuilder
{
    private const int Float = 5126;
    private const int UnsignedShort = 5123;
    private const int UnsignedInt = 5125;
    private const int UnsignedByte = 5121;

    private readonly MemoryStream _buffer = new();
    private readonly List<string> _views = [];
    private readonly List<string> _accessors = [];
    private readonly List<string> _meshes = [];
    private readonly List<string> _materials = [];
    private readonly List<string> _textures = [];
    private readonly List<string> _images = [];
    private readonly List<string> _nodes = [];
    private readonly List<string> _skins = [];
    private readonly List<string> _animations = [];
    private readonly List<string> _scenes = [];
    private readonly List<string> _samplers = [];

    /// <summary>Appends a buffer view and returns its index.</summary>
    public int View(byte[] bytes, int? stride = null)
    {
        while (_buffer.Length % 4 != 0)
        {
            _buffer.WriteByte(0);
        }

        var offset = (int)_buffer.Length;
        _buffer.Write(bytes, 0, bytes.Length);
        _views.Add($"{{\"buffer\":0,\"byteOffset\":{offset},\"byteLength\":{bytes.Length}{(stride is { } s ? $",\"byteStride\":{s}" : string.Empty)}}}");
        return _views.Count - 1;
    }

    private int Accessor(int view, int componentType, string type, int count, string extra = "")
    {
        _accessors.Add($"{{\"bufferView\":{view},\"componentType\":{componentType},\"type\":\"{type}\",\"count\":{count}{extra}}}");
        return _accessors.Count - 1;
    }

    /// <summary>A float accessor of <paramref name="type"/> (SCALAR, VEC2, VEC3, VEC4).</summary>
    public int Floats(float[] values, string type)
    {
        var width = type switch { "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, _ => throw new ArgumentException(type) };
        var bytes = new byte[values.Length * 4];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return Accessor(View(bytes), Float, type, values.Length / width);
    }

    /// <summary>A float accessor whose elements sit in an interleaved view with a stride, so the importer has to honour <c>byteStride</c>.</summary>
    public int InterleavedVec3AndVec2(float[] positions, float[] uvs, out int uvAccessor)
    {
        var count = positions.Length / 3;
        var bytes = new byte[count * 20];
        for (var i = 0; i < count; i++)
        {
            Buffer.BlockCopy(positions, i * 12, bytes, i * 20, 12);
            Buffer.BlockCopy(uvs, i * 8, bytes, (i * 20) + 12, 8);
        }

        var view = View(bytes, 20);
        var position = Accessor(view, Float, "VEC3", count);
        _accessors.Add($"{{\"bufferView\":{view},\"byteOffset\":12,\"componentType\":{Float},\"type\":\"VEC2\",\"count\":{count}}}");
        uvAccessor = _accessors.Count - 1;
        return position;
    }

    /// <summary>16-bit indices.</summary>
    public int Indices16(ushort[] values)
    {
        var bytes = new byte[values.Length * 2];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return Accessor(View(bytes), UnsignedShort, "SCALAR", values.Length);
    }

    /// <summary>32-bit indices.</summary>
    public int Indices32(uint[] values)
    {
        var bytes = new byte[values.Length * 4];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return Accessor(View(bytes), UnsignedInt, "SCALAR", values.Length);
    }

    /// <summary>8-bit indices.</summary>
    public int Indices8(byte[] values) => Accessor(View(values), UnsignedByte, "SCALAR", values.Length);

    /// <summary>Texture coordinates stored as normalised unsigned 16-bit integers.</summary>
    public int NormalizedUvs16(ushort[] values)
    {
        var bytes = new byte[values.Length * 2];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return Accessor(View(bytes), UnsignedShort, "VEC2", values.Length / 2, ",\"normalized\":true");
    }

    /// <summary>MAT4 float accessor: the matrices laid end to end, 16 floats each, in glTF's column-major order.</summary>
    public int Matrices(float[] values)
    {
        var bytes = new byte[values.Length * 4];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return Accessor(View(bytes), Float, "MAT4", values.Length / 16);
    }

    /// <summary>JOINTS_0 stored as unsigned bytes, four per vertex.</summary>
    public int Joints8(byte[] values) => Accessor(View(values), UnsignedByte, "VEC4", values.Length / 4);

    /// <summary>JOINTS_0 stored as unsigned 16-bit integers, four per vertex.</summary>
    public int Joints16(ushort[] values)
    {
        var bytes = new byte[values.Length * 2];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return Accessor(View(bytes), UnsignedShort, "VEC4", values.Length / 4);
    }

    /// <summary>Adds a skin whose joints are the nodes <paramref name="joints"/>, with its inverse bind matrices in the MAT4 accessor <paramref name="inverseBind"/> when given.</summary>
    public int Skin(string? name, int[] joints, int? inverseBind = null, int? skeleton = null)
    {
        var text = new StringBuilder("{");
        if (name is not null)
        {
            text.Append($"\"name\":\"{name}\",");
        }

        text.Append($"\"joints\":[{string.Join(",", joints)}]");
        if (inverseBind is { } ibm)
        {
            text.Append($",\"inverseBindMatrices\":{ibm}");
        }

        if (skeleton is { } root)
        {
            text.Append($",\"skeleton\":{root}");
        }

        _skins.Add(text.Append('}').ToString());
        return _skins.Count - 1;
    }

    /// <summary>Adds an animation: each channel gets its own sampler, with the keys and values written to float accessors.</summary>
    public int Animation(string? name, params GltfChannel[] channels)
    {
        var samplers = new List<string>();
        var targets = new List<string>();
        foreach (var channel in channels)
        {
            var input = Floats(channel.Times, "SCALAR");
            var type = channel.Path == "rotation" ? "VEC4" : channel.Path == "weights" ? "SCALAR" : "VEC3";
            var output = Floats(channel.Values, type);
            samplers.Add($"{{\"input\":{input},\"output\":{output},\"interpolation\":\"{channel.Interpolation}\"}}");
            targets.Add($"{{\"sampler\":{samplers.Count - 1},\"target\":{{\"node\":{channel.Node},\"path\":\"{channel.Path}\"}}}}");
        }

        var label = name is null ? string.Empty : $"\"name\":\"{name}\",";
        _animations.Add($"{{{label}\"samplers\":[{string.Join(",", samplers)}],\"channels\":[{string.Join(",", targets)}]}}");
        return _animations.Count - 1;
    }

    /// <summary>Adds a scene of the root nodes <paramref name="nodes"/>.</summary>
    public int Scene(params int[] nodes)
    {
        _scenes.Add($"{{\"nodes\":[{string.Join(",", nodes)}]}}");
        return _scenes.Count - 1;
    }

    /// <summary>Adds a sampler from the JSON of its body, such as <c>"wrapS":33071</c>, and returns its index.</summary>
    public int Sampler(string body)
    {
        _samplers.Add("{" + body + "}");
        return _samplers.Count - 1;
    }

    /// <summary>Adds an image that is read from <paramref name="uri"/> next to the model.</summary>
    public int ImageFile(string uri)
    {
        _images.Add($"{{\"uri\":\"{uri}\"}}");
        return _images.Count - 1;
    }

    /// <summary>Adds an image whose bytes are in a buffer view (how a <c>.glb</c> carries a PNG).</summary>
    public int ImageInView(byte[] png)
    {
        var view = View(png);
        _images.Add($"{{\"bufferView\":{view},\"mimeType\":\"image/png\"}}");
        return _images.Count - 1;
    }

    /// <summary>Adds a texture of <paramref name="image"/>, read through the sampler <paramref name="sampler"/> when given.</summary>
    public int Texture(int image, int? sampler = null)
    {
        _textures.Add(sampler is { } s ? $"{{\"sampler\":{s},\"source\":{image}}}" : $"{{\"source\":{image}}}");
        return _textures.Count - 1;
    }

    /// <summary>Adds a material from the JSON of its body, such as <c>"pbrMetallicRoughness":{...}</c>.</summary>
    public int Material(string name, string body)
    {
        _materials.Add($"{{\"name\":\"{name}\",{body}}}");
        return _materials.Count - 1;
    }

    /// <summary>Adds a mesh from the JSON of its primitives.</summary>
    public int Mesh(string name, params string[] primitives)
    {
        _meshes.Add($"{{\"name\":\"{name}\",\"primitives\":[{string.Join(",", primitives)}]}}");
        return _meshes.Count - 1;
    }

    /// <summary>Adds a node.</summary>
    public int Node(string body)
    {
        _nodes.Add("{" + body + "}");
        return _nodes.Count - 1;
    }

    /// <summary>One triangle-list primitive.</summary>
    public static string Primitive(int position, int? normal = null, int? uv = null, int? tangent = null, int? indices = null, int? material = null, int? mode = null, int? joints = null, int? weights = null)
    {
        var attributes = new StringBuilder($"\"POSITION\":{position}");
        if (normal is { } n)
        {
            attributes.Append($",\"NORMAL\":{n}");
        }

        if (uv is { } t)
        {
            attributes.Append($",\"TEXCOORD_0\":{t}");
        }

        if (tangent is { } g)
        {
            attributes.Append($",\"TANGENT\":{g}");
        }

        if (joints is { } j)
        {
            attributes.Append($",\"JOINTS_0\":{j}");
        }

        if (weights is { } w)
        {
            attributes.Append($",\"WEIGHTS_0\":{w}");
        }

        var text = new StringBuilder($"{{\"attributes\":{{{attributes}}}");
        if (indices is { } i)
        {
            text.Append($",\"indices\":{i}");
        }

        if (material is { } m)
        {
            text.Append($",\"material\":{m}");
        }

        if (mode is { } d)
        {
            text.Append($",\"mode\":{d}");
        }

        return text.Append('}').ToString();
    }

    private string Json(string? bufferUri, string extra)
    {
        var parts = new List<string> { "\"asset\":{\"version\":\"2.0\"}" };
        if (extra.Length > 0)
        {
            parts.Add(extra);
        }

        var length = _buffer.Length;
        parts.Add(bufferUri is null ? $"\"buffers\":[{{\"byteLength\":{length}}}]" : $"\"buffers\":[{{\"byteLength\":{length},\"uri\":\"{bufferUri}\"}}]");
        Add(parts, "bufferViews", _views);
        Add(parts, "accessors", _accessors);
        Add(parts, "images", _images);
        Add(parts, "samplers", _samplers);
        Add(parts, "textures", _textures);
        Add(parts, "materials", _materials);
        Add(parts, "meshes", _meshes);
        Add(parts, "nodes", _nodes);
        Add(parts, "skins", _skins);
        Add(parts, "animations", _animations);
        Add(parts, "scenes", _scenes);
        if (_scenes.Count > 0)
        {
            parts.Add("\"scene\":0");
        }

        return "{" + string.Join(",", parts) + "}";
    }

    private static void Add(List<string> parts, string key, List<string> items)
    {
        if (items.Count > 0)
        {
            parts.Add($"\"{key}\":[{string.Join(",", items)}]");
        }
    }

    /// <summary>The model as <c>.gltf</c> text with the buffer inline as a data URI. <paramref name="extra"/> is more top-level JSON, such as <c>"extensionsRequired":[...]</c>.</summary>
    public byte[] ToGltf(string extra = "")
    {
        var uri = "data:application/octet-stream;base64," + Convert.ToBase64String(_buffer.ToArray());
        return new UTF8Encoding(false).GetBytes(Json(uri, extra));
    }

    /// <summary>The model as a binary <c>.glb</c>.</summary>
    public byte[] ToGlb()
    {
        var json = new UTF8Encoding(false).GetBytes(Json(null, string.Empty));
        var jsonPadded = Pad(json, (byte)' ');
        var bin = Pad(_buffer.ToArray(), 0);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(0x46546C67u);
        writer.Write(2u);
        writer.Write((uint)(12 + 8 + jsonPadded.Length + 8 + bin.Length));
        writer.Write((uint)jsonPadded.Length);
        writer.Write(0x4E4F534Au);
        writer.Write(jsonPadded);
        writer.Write((uint)bin.Length);
        writer.Write(0x004E4942u);
        writer.Write(bin);
        writer.Flush();
        return stream.ToArray();
    }

    private static byte[] Pad(byte[] bytes, byte fill)
    {
        var length = (bytes.Length + 3) & ~3;
        var padded = new byte[length];
        Array.Copy(bytes, padded, bytes.Length);
        for (var i = bytes.Length; i < length; i++)
        {
            padded[i] = fill;
        }

        return padded;
    }

    /// <summary>The square in the XY plane from (0, 0) to (1, 1), facing +Z, with the usual texture coordinates (the top of the image on the top edge): its tangent is +X.</summary>
    public static readonly float[] QuadPositions = [0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0];

    /// <summary>Normals of <see cref="QuadPositions"/>.</summary>
    public static readonly float[] QuadNormals = [0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1];

    /// <summary>Texture coordinates of <see cref="QuadPositions"/>: V is 1 along the bottom edge, 0 along the top, as an image's rows run.</summary>
    public static readonly float[] QuadUvs = [0, 1, 1, 1, 1, 0, 0, 0];

    /// <summary>Two triangles over the four corners, counter-clockwise seen from +Z.</summary>
    public static readonly ushort[] QuadIndices = [0, 1, 2, 0, 2, 3];

    /// <summary>The quad as one mesh with one material that has only factors. <paramref name="path"/> is where the model will be put.</summary>
    public static GltfBuilder Quad(out int mesh)
    {
        var b = new GltfBuilder();
        var position = b.Floats(QuadPositions, "VEC3");
        var normal = b.Floats(QuadNormals, "VEC3");
        var uv = b.Floats(QuadUvs, "VEC2");
        var indices = b.Indices16(QuadIndices);
        var material = b.Material("Copper", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[1,0.5,0.25,1],\"metallicFactor\":0.25,\"roughnessFactor\":0.75},\"emissiveFactor\":[0,0,0.5]");
        mesh = b.Mesh("Quad", Primitive(position, normal, uv, indices: indices, material: material));
        return b;
    }

    /// <summary>A culture-proof float literal for JSON written by tests.</summary>
    public static string Num(float value) => value.ToString("R", CultureInfo.InvariantCulture);
}

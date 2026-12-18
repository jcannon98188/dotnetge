using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Stress3D.Presentation;

/// <summary>One animation channel for <see cref="GltfWriter.Animation"/>: the node and path it drives, its key times and its output values, interpolated linearly.</summary>
internal readonly record struct GltfChannel(int Node, string Path, float[] Times, float[] Values);

/// <summary>
/// A small glTF 2.0 writer: lays buffers out and writes the JSON as a <c>.gltf</c> with its buffer inline as a data URI. The demo's world and its crowd are written with it at start, imported and baked
/// by the Content Build like any model a Game ships, so the sample has no content folder. It writes only what the demo uses.
/// </summary>
internal sealed class GltfWriter
{
    private const int Float = 5126;
    private const int UnsignedShort = 5123;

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

    /// <summary>A float accessor of <paramref name="type"/> (SCALAR, VEC2, VEC3 or VEC4).</summary>
    public int Floats(float[] values, string type)
    {
        var width = type switch { "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, _ => throw new ArgumentException(type) };
        var bytes = new byte[values.Length * 4];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return Accessor(View(bytes), Float, type, values.Length / width);
    }

    /// <summary>16-bit indices.</summary>
    public int Indices16(ushort[] values)
    {
        var bytes = new byte[values.Length * 2];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return Accessor(View(bytes), UnsignedShort, "SCALAR", values.Length);
    }

    /// <summary>MAT4 accessor: the matrices end to end, 16 floats each, in glTF's column-major order.</summary>
    public int Matrices(float[] values)
    {
        var bytes = new byte[values.Length * 4];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return Accessor(View(bytes), Float, "MAT4", values.Length / 16);
    }

    /// <summary>JOINTS_0 as unsigned 16-bit integers, four per vertex.</summary>
    public int Joints16(ushort[] values)
    {
        var bytes = new byte[values.Length * 2];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return Accessor(View(bytes), UnsignedShort, "VEC4", values.Length / 4);
    }

    /// <summary>Adds a skin whose joints are the nodes <paramref name="joints"/>, with its inverse bind matrices in <paramref name="inverseBind"/>.</summary>
    public int Skin(string name, int[] joints, int inverseBind)
    {
        _skins.Add($"{{\"name\":\"{name}\",\"joints\":[{string.Join(",", joints)}],\"inverseBindMatrices\":{inverseBind}}}");
        return _skins.Count - 1;
    }

    /// <summary>Adds an animation: each channel gets its own linear sampler.</summary>
    public int Animation(string name, params GltfChannel[] channels)
    {
        var samplers = new List<string>();
        var targets = new List<string>();
        foreach (var channel in channels)
        {
            var input = Floats(channel.Times, "SCALAR");
            var output = Floats(channel.Values, channel.Path == "rotation" ? "VEC4" : "VEC3");
            samplers.Add($"{{\"input\":{input},\"output\":{output},\"interpolation\":\"LINEAR\"}}");
            targets.Add($"{{\"sampler\":{samplers.Count - 1},\"target\":{{\"node\":{channel.Node},\"path\":\"{channel.Path}\"}}}}");
        }

        _animations.Add($"{{\"name\":\"{name}\",\"samplers\":[{string.Join(",", samplers)}],\"channels\":[{string.Join(",", targets)}]}}");
        return _animations.Count - 1;
    }

    /// <summary>Adds a scene of the root nodes <paramref name="nodes"/>.</summary>
    public int Scene(params int[] nodes)
    {
        _scenes.Add($"{{\"nodes\":[{string.Join(",", nodes)}]}}");
        return _scenes.Count - 1;
    }

    /// <summary>Adds an image that is read from <paramref name="uri"/> next to the model.</summary>
    public int ImageFile(string uri)
    {
        _images.Add($"{{\"uri\":\"{uri}\"}}");
        return _images.Count - 1;
    }

    /// <summary>Adds a texture of <paramref name="image"/>.</summary>
    public int Texture(int image)
    {
        _textures.Add($"{{\"source\":{image}}}");
        return _textures.Count - 1;
    }

    /// <summary>Adds a material from the JSON of its body, such as <c>"pbrMetallicRoughness":{...}</c>.</summary>
    public int Material(string name, string body)
    {
        _materials.Add($"{{\"name\":\"{name}\",{body}}}");
        return _materials.Count - 1;
    }

    /// <summary>Adds a mesh of one primitive.</summary>
    public int Mesh(string name, string primitive)
    {
        _meshes.Add($"{{\"name\":\"{name}\",\"primitives\":[{primitive}]}}");
        return _meshes.Count - 1;
    }

    /// <summary>Adds a node from the JSON of its body.</summary>
    public int Node(string body)
    {
        _nodes.Add("{" + body + "}");
        return _nodes.Count - 1;
    }

    /// <summary>One triangle-list primitive.</summary>
    public static string Primitive(int position, int normal, int uv, int indices, int material, int? joints = null, int? weights = null)
    {
        var attributes = new StringBuilder($"\"POSITION\":{position},\"NORMAL\":{normal},\"TEXCOORD_0\":{uv}");
        if (joints is { } j)
        {
            attributes.Append($",\"JOINTS_0\":{j}");
        }

        if (weights is { } w)
        {
            attributes.Append($",\"WEIGHTS_0\":{w}");
        }

        return $"{{\"attributes\":{{{attributes}}},\"indices\":{indices},\"material\":{material}}}";
    }

    /// <summary>The model as <c>.gltf</c> text with the buffer inline as a data URI.</summary>
    public byte[] ToGltf()
    {
        var uri = "data:application/octet-stream;base64," + Convert.ToBase64String(_buffer.ToArray());
        var parts = new List<string> { "\"asset\":{\"version\":\"2.0\"}", $"\"buffers\":[{{\"byteLength\":{_buffer.Length},\"uri\":\"{uri}\"}}]" };
        Add(parts, "bufferViews", _views);
        Add(parts, "accessors", _accessors);
        Add(parts, "images", _images);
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

        return new UTF8Encoding(false).GetBytes("{" + string.Join(",", parts) + "}");
    }

    private int View(byte[] bytes)
    {
        while (_buffer.Length % 4 != 0)
        {
            _buffer.WriteByte(0);
        }

        var offset = (int)_buffer.Length;
        _buffer.Write(bytes, 0, bytes.Length);
        _views.Add($"{{\"buffer\":0,\"byteOffset\":{offset},\"byteLength\":{bytes.Length}}}");
        return _views.Count - 1;
    }

    private int Accessor(int view, int componentType, string type, int count)
    {
        _accessors.Add($"{{\"bufferView\":{view},\"componentType\":{componentType},\"type\":\"{type}\",\"count\":{count}}}");
        return _accessors.Count - 1;
    }

    private static void Add(List<string> parts, string key, List<string> items)
    {
        if (items.Count > 0)
        {
            parts.Add($"\"{key}\":[{string.Join(",", items)}]");
        }
    }
}

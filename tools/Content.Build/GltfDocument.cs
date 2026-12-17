using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using DotNetGE.Assets;
using DotNetGE.Graphics;

namespace DotNetGE.Content.Build;

/// <summary>Raised when a glTF model cannot be imported: it is malformed, or it uses something the engine's importer does not take. The message names the model, the part and what to change.</summary>
public sealed class GltfException : Exception
{
    /// <summary>Creates the exception.</summary>
    public GltfException(string message)
        : base(message)
    {
    }
}

/// <summary>Reads values out of the dictionaries and lists <see cref="MiniJson"/> makes, with the glTF defaults and the errors a model deserves.</summary>
internal static class Js
{
    public static Dictionary<string, object?>? Obj(object? value, string key)
    {
        if (value is Dictionary<string, object?> parent && parent.TryGetValue(key, out var child) && child is not null)
        {
            return child as Dictionary<string, object?> ?? throw new GltfException("The glTF '" + key + "' must be an object.");
        }

        return null;
    }

    public static List<object?> Arr(object? value, string key)
    {
        if (value is Dictionary<string, object?> parent && parent.TryGetValue(key, out var child) && child is not null)
        {
            return child as List<object?> ?? throw new GltfException("The glTF '" + key + "' must be an array.");
        }

        return new List<object?>();
    }

    public static double? Num(object? value, string key)
    {
        if (value is Dictionary<string, object?> parent && parent.TryGetValue(key, out var child) && child is not null)
        {
            return child is double number ? number : throw new GltfException("The glTF '" + key + "' must be a number.");
        }

        return null;
    }

    public static int? Int(object? value, string key)
    {
        var number = Num(value, key);
        if (number is null)
        {
            return null;
        }

        if (number.Value != Math.Floor(number.Value) || number.Value < 0 || number.Value > int.MaxValue)
        {
            throw new GltfException("The glTF '" + key + "' must be a whole number from 0, not " + number.Value.ToString(CultureInfo.InvariantCulture) + ".");
        }

        return (int)number.Value;
    }

    public static string? Str(object? value, string key)
    {
        if (value is Dictionary<string, object?> parent && parent.TryGetValue(key, out var child) && child is not null)
        {
            return child as string ?? throw new GltfException("The glTF '" + key + "' must be a string.");
        }

        return null;
    }

    public static bool? Bool(object? value, string key)
    {
        if (value is Dictionary<string, object?> parent && parent.TryGetValue(key, out var child) && child is not null)
        {
            return child is bool flag ? flag : throw new GltfException("The glTF '" + key + "' must be true or false.");
        }

        return null;
    }

    public static float[] Floats(object? value, string key, float[] fallback)
    {
        if (!(value is Dictionary<string, object?> parent) || !parent.TryGetValue(key, out var child) || child is null)
        {
            return fallback;
        }

        if (!(child is List<object?> list) || list.Count != fallback.Length)
        {
            throw new GltfException("The glTF '" + key + "' must be an array of " + fallback.Length + " numbers.");
        }

        var result = new float[list.Count];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = list[i] is double number ? (float)number : throw new GltfException("The glTF '" + key + "' must be an array of numbers.");
        }

        return result;
    }
}

/// <summary>One accessor's view of a buffer, with everything needed to walk its elements.</summary>
internal sealed class GltfAccessor
{
    public GltfAccessor(byte[]? data, int offset, int stride, int count, int componentType, int components, bool normalized)
    {
        Data = data;
        Offset = offset;
        Stride = stride;
        Count = count;
        ComponentType = componentType;
        Components = components;
        Normalized = normalized;
    }

    public byte[]? Data { get; }

    public int Offset { get; }

    public int Stride { get; }

    public int Count { get; }

    public int ComponentType { get; }

    public int Components { get; }

    public bool Normalized { get; }
}

/// <summary>
/// A glTF 2.0 model read from a <c>.gltf</c> or a <c>.glb</c>: its JSON, its buffers (inline, beside the model or in the binary chunk) and the helpers that give the importers the parts they bake,
/// under the sub-asset names the engine gives them (ADR 0023): <c>meshes/Name</c>, <c>materials/Name</c> and <c>images/N-usage</c>, a name being replaced by the part's index when it is empty,
/// not valid in a path or shared with another part of the same kind.
/// </summary>
internal sealed class GltfDocument
{
    private const int Float = 5126;
    private const uint GlbMagic = 0x46546C67;
    private const uint JsonChunk = 0x4E4F534A;
    private const uint BinChunk = 0x004E4942;

    private readonly string _path;
    private readonly string _folder;
    private readonly ISourceFiles? _files;
    private readonly byte[]?[] _buffers;
    private readonly byte[]? _binaryChunk;
    private readonly Dictionary<string, object?> _root;

    private GltfDocument(string path, ISourceFiles? files, Dictionary<string, object?> root, byte[]? binaryChunk)
    {
        _path = path;
        _files = files;
        _root = root;
        _binaryChunk = binaryChunk;
        var slash = path.LastIndexOf('/');
        _folder = slash < 0 ? string.Empty : path.Substring(0, slash + 1);
        var asset = Js.Obj(root, "asset") ?? throw new GltfException("The model '" + path + "' has no 'asset' block, so it is not a glTF file.");
        var version = Js.Str(asset, "version");
        if (version is null || !version.StartsWith("2.", StringComparison.Ordinal))
        {
            throw new GltfException("The model '" + path + "' is glTF version '" + (version ?? "none") + "'; the importer reads glTF 2.0.");
        }

        foreach (var required in Js.Arr(root, "extensionsRequired"))
        {
            throw new GltfException("The model '" + path + "' requires the extension '" + required + "', which the importer does not support.");
        }

        _buffers = new byte[]?[Js.Arr(root, "buffers").Count];
        Meshes = Names("meshes", "name");
        Materials = Names("materials", "name");
        Skins = Names("skins", "name");
        Animations = Names("animations", "name");
    }

    public string Path => _path;

    /// <summary>The model's JSON object.</summary>
    public Dictionary<string, object?> Root => _root;

    public IReadOnlyList<string> Meshes { get; }

    public IReadOnlyList<string> Materials { get; }

    /// <summary>The sub-asset name of each skin (<c>skeletons/Name</c>).</summary>
    public IReadOnlyList<string> Skins { get; }

    /// <summary>The sub-asset name of each animation (<c>animations/Name</c>).</summary>
    public IReadOnlyList<string> Animations { get; }

    public List<object?> NodeList => Js.Arr(_root, "nodes");

    public List<object?> SkinList => Js.Arr(_root, "skins");

    public List<object?> AnimationList => Js.Arr(_root, "animations");

    public List<object?> MeshList => Js.Arr(_root, "meshes");

    public List<object?> MaterialList => Js.Arr(_root, "materials");

    /// <summary>The bytes of buffer <paramref name="index"/>, read the first time they are asked for.</summary>
    private byte[] Buffer(int index)
    {
        var existing = _buffers[index];
        if (existing is not null)
        {
            return existing;
        }

        var definition = Js.Arr(_root, "buffers")[index];
        var uri = Js.Str(definition, "uri");
        var length = Js.Int(definition, "byteLength") ?? 0;
        byte[] data;
        if (uri is null)
        {
            data = index == 0 && _binaryChunk is not null ? _binaryChunk : throw new GltfException("The buffer " + index + " of '" + _path + "' has no uri and there is no binary chunk to hold it.");
        }
        else
        {
            data = ReadUri(uri, "the buffer " + index);
        }

        if (data.Length < length)
        {
            throw new GltfException("The buffer " + index + " of '" + _path + "' is " + data.Length + " bytes where " + length + " were declared.");
        }

        _buffers[index] = data;
        return data;
    }

    /// <summary>Reads a model. <paramref name="files"/> gives the buffers and images that sit beside it; without it only a model that keeps its data in itself can be read in full.</summary>
    public static GltfDocument Parse(string path, byte[] bytes, ISourceFiles? files)
    {
        byte[]? binary = null;
        string json;
        if (bytes.Length >= 12 && BitConverter.ToUInt32(bytes, 0) == GlbMagic)
        {
            var total = (int)Math.Min(BitConverter.ToUInt32(bytes, 8), (uint)bytes.Length);
            var position = 12;
            string? text = null;
            while (position + 8 <= total)
            {
                var length = (int)BitConverter.ToUInt32(bytes, position);
                var kind = BitConverter.ToUInt32(bytes, position + 4);
                position += 8;
                if (length < 0 || position + length > total)
                {
                    throw new GltfException("The model '" + path + "' is a .glb whose chunk runs past the end of the file.");
                }

                if (kind == JsonChunk && text is null)
                {
                    text = new UTF8Encoding(false).GetString(bytes, position, length);
                }
                else if (kind == BinChunk && binary is null)
                {
                    binary = new byte[length];
                    Array.Copy(bytes, position, binary, 0, length);
                }

                position += (length + 3) & ~3;
            }

            json = text ?? throw new GltfException("The model '" + path + "' is a .glb with no JSON chunk.");
        }
        else
        {
            json = new UTF8Encoding(false).GetString(bytes);
        }

        var root = MiniJson.Parse(json, "glTF model '" + path + "'", message => new GltfException(message)) as Dictionary<string, object?>
            ?? throw new GltfException("The model '" + path + "' is not a glTF file: its JSON is not an object.");
        return new GltfDocument(path, files, root, binary);
    }

    /// <summary>The 64-bit FNV-1a hash, as hex, of every external file the model's buffers read, so a changed <c>.bin</c> changes the build.</summary>
    public string ExternalDigest()
    {
        var hash = 14695981039346656037UL;
        foreach (var buffer in Js.Arr(_root, "buffers"))
        {
            var uri = Js.Str(buffer, "uri");
            if (uri is null || uri.StartsWith("data:", StringComparison.Ordinal))
            {
                continue;
            }

            var bytes = ReadUri(uri, "a buffer");
            foreach (var c in uri)
            {
                hash = (hash ^ c) * 1099511628211UL;
            }

            foreach (var b in bytes)
            {
                hash = (hash ^ b) * 1099511628211UL;
            }
        }

        return hash.ToString("x16", CultureInfo.InvariantCulture);
    }

    /// <summary>The sub-asset fragment of the mesh at <paramref name="index"/>.</summary>
    public string MeshFragment(int index) => "meshes/" + Meshes[index];

    /// <summary>The sub-asset fragment of the material at <paramref name="index"/>.</summary>
    public string MaterialFragment(int index) => "materials/" + Materials[index];

    /// <summary>The Asset Id the material at <paramref name="index"/> bakes under.</summary>
    public ulong MaterialId(int index) => AssetIdentity.Hash(AssetIdentity.Normalize(_path), MaterialFragment(index));

    /// <summary>The index of the mesh a fragment names.</summary>
    public int FindMesh(string? fragment)
    {
        for (var i = 0; i < Meshes.Count; i++)
        {
            if (string.Equals(MeshFragment(i), fragment, StringComparison.Ordinal))
            {
                return i;
            }
        }

        throw new GltfException("The model '" + _path + "' has no mesh '" + fragment + "'.");
    }

    /// <summary>The index of the material a fragment names.</summary>
    public int FindMaterial(string? fragment)
    {
        for (var i = 0; i < Materials.Count; i++)
        {
            if (string.Equals(MaterialFragment(i), fragment, StringComparison.Ordinal))
            {
                return i;
            }
        }

        throw new GltfException("The model '" + _path + "' has no material '" + fragment + "'.");
    }

    /// <summary>The index of the image a texture reads, checking the texture exists.</summary>
    public int ImageOfTexture(int texture)
    {
        var textures = Js.Arr(_root, "textures");
        if (texture >= textures.Count)
        {
            throw new GltfException("The model '" + _path + "' uses texture " + texture + " and has " + textures.Count + ".");
        }

        return Js.Int(textures[texture], "source") ?? throw new GltfException("The texture " + texture + " of '" + _path + "' has no image 'source' (a texture extension such as KHR_texture_basisu is not supported).");
    }

    /// <summary>
    /// How a texture is read outside 0 to 1, from the sampler it names (<c>wrapS</c> across the picture, <c>wrapT</c> down it): repeat when it names no sampler or no wrap mode, as glTF defines. The sampler's
    /// filters are not read, the engine's materials filter linearly.
    /// </summary>
    public void WrapOfTexture(int texture, string material, out MaterialWrapKind across, out MaterialWrapKind down)
    {
        across = MaterialWrapKind.Repeat;
        down = MaterialWrapKind.Repeat;
        var textures = Js.Arr(_root, "textures");
        if (texture >= textures.Count)
        {
            throw new GltfException("The model '" + _path + "' uses texture " + texture + " and has " + textures.Count + ".");
        }

        var sampler = Js.Int(textures[texture], "sampler");
        if (sampler is null)
        {
            return;
        }

        var samplers = Js.Arr(_root, "samplers");
        if (sampler.Value < 0 || sampler.Value >= samplers.Count)
        {
            throw new GltfException("The texture " + texture + " of '" + _path + "' uses sampler " + sampler.Value + " and the model has " + samplers.Count + ".");
        }

        across = WrapMode(Js.Int(samplers[sampler.Value], "wrapS"), "wrapS", sampler.Value, material);
        down = WrapMode(Js.Int(samplers[sampler.Value], "wrapT"), "wrapT", sampler.Value, material);
    }

    private MaterialWrapKind WrapMode(int? value, string axis, int sampler, string material)
    {
        switch (value)
        {
            case null:
            case 10497:
                return MaterialWrapKind.Repeat;
            case 33071:
                return MaterialWrapKind.ClampToEdge;
            case 33648:
                return MaterialWrapKind.MirroredRepeat;
            default:
                throw new GltfException("The sampler " + sampler + " of '" + _path + "', which the material '" + material + "' reads through, has " + axis + " " + value.Value + "; it must be 10497 (repeat), 33071 (clamp to edge) or 33648 (mirrored repeat).");
        }
    }

    /// <summary>The bytes of an image, which must be a PNG.</summary>
    public byte[] ImageBytes(int image)
    {
        var images = Js.Arr(_root, "images");
        if (image >= images.Count)
        {
            throw new GltfException("The model '" + _path + "' uses image " + image + " and has " + images.Count + ".");
        }

        var uri = Js.Str(images[image], "uri");
        byte[] bytes;
        if (uri is not null)
        {
            bytes = ReadUri(uri, "the image '" + uri + "'");
        }
        else
        {
            var view = Js.Int(images[image], "bufferView") ?? throw new GltfException("The image " + image + " of '" + _path + "' has neither a uri nor a bufferView.");
            var accessor = ViewBytes(view);
            bytes = accessor;
        }

        if (bytes.Length < 8 || bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47)
        {
            throw new GltfException("The image " + image + (uri is null ? string.Empty : " ('" + uri + "')") + " of '" + _path + "' is not a PNG; the engine bakes PNG textures (ADR 0023), so convert it.");
        }

        return bytes;
    }

    /// <summary>The accessor <paramref name="index"/>, checked to be of one of the glTF types with <paramref name="components"/> components.</summary>
    public GltfAccessor Accessor(int index, int components, string what)
    {
        var accessors = Js.Arr(_root, "accessors");
        if (index >= accessors.Count)
        {
            throw new GltfException("The " + what + " of '" + _path + "' uses accessor " + index + " and the model has " + accessors.Count + ".");
        }

        var accessor = accessors[index];
        if (Js.Obj(accessor, "sparse") is not null)
        {
            throw new GltfException("The " + what + " of '" + _path + "' uses a sparse accessor, which the importer does not support.");
        }

        var type = Js.Str(accessor, "type") ?? throw new GltfException("The accessor " + index + " of '" + _path + "' has no type.");
        var width = type switch { "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, "MAT2" => 4, "MAT3" => 9, "MAT4" => 16, _ => throw new GltfException("The accessor " + index + " of '" + _path + "' has the type '" + type + "'.") };
        if (width != components)
        {
            throw new GltfException("The " + what + " of '" + _path + "' must be a " + (components == 1 ? "SCALAR" : "VEC" + components) + " accessor and accessor " + index + " is " + type + ".");
        }

        var componentType = Js.Int(accessor, "componentType") ?? throw new GltfException("The accessor " + index + " of '" + _path + "' has no componentType.");
        var count = Js.Int(accessor, "count") ?? throw new GltfException("The accessor " + index + " of '" + _path + "' has no count.");
        var normalized = Js.Bool(accessor, "normalized") ?? false;
        var elementSize = components * ComponentSize(componentType, index);
        var view = Js.Int(accessor, "bufferView");
        if (view is null)
        {
            return new GltfAccessor(null, 0, elementSize, count, componentType, components, normalized);
        }

        var views = Js.Arr(_root, "bufferViews");
        if (view.Value >= views.Count)
        {
            throw new GltfException("The accessor " + index + " of '" + _path + "' uses bufferView " + view.Value + " and the model has " + views.Count + ".");
        }

        var bufferIndex = Js.Int(views[view.Value], "buffer") ?? 0;
        if (bufferIndex >= _buffers.Length)
        {
            throw new GltfException("The bufferView " + view.Value + " of '" + _path + "' uses buffer " + bufferIndex + ".");
        }

        var data = Buffer(bufferIndex);
        var viewOffset = Js.Int(views[view.Value], "byteOffset") ?? 0;
        var stride = Js.Int(views[view.Value], "byteStride") ?? 0;
        var offset = viewOffset + (Js.Int(accessor, "byteOffset") ?? 0);
        var step = stride == 0 ? elementSize : stride;
        var end = count == 0 ? offset : offset + ((count - 1) * (long)step) + elementSize;
        if (end > data.Length)
        {
            throw new GltfException("The accessor " + index + " of '" + _path + "' reads up to byte " + end + " of a buffer of " + data.Length + ".");
        }

        return new GltfAccessor(data, offset, step, count, componentType, components, normalized);
    }

    /// <summary>Reads an accessor as floats, converting normalised integers; the elements are laid end to end.</summary>
    public static float[] ReadFloats(GltfAccessor accessor, string what, string path)
    {
        var result = new float[accessor.Count * accessor.Components];
        if (accessor.Data is null)
        {
            return result;
        }

        var size = ComponentSize(accessor.ComponentType, 0);
        for (var i = 0; i < accessor.Count; i++)
        {
            for (var c = 0; c < accessor.Components; c++)
            {
                var at = accessor.Offset + (i * accessor.Stride) + (c * size);
                float value;
                switch (accessor.ComponentType)
                {
                    case Float:
                        value = BitConverter.ToSingle(accessor.Data, at);
                        break;
                    case 5121 when accessor.Normalized:
                        value = accessor.Data[at] / 255f;
                        break;
                    case 5123 when accessor.Normalized:
                        value = BitConverter.ToUInt16(accessor.Data, at) / 65535f;
                        break;
                    default:
                        throw new GltfException("The " + what + " of '" + path + "' is stored as component type " + accessor.ComponentType + (accessor.Normalized ? " (normalised)" : string.Empty) + "; the importer reads 32-bit floats, and normalised 8- or 16-bit unsigned integers for texture coordinates.");
                }

                result[(i * accessor.Components) + c] = value;
            }
        }

        return result;
    }

    /// <summary>Reads an index accessor of 8, 16 or 32-bit unsigned integers.</summary>
    public static uint[] ReadIndices(GltfAccessor accessor, string path)
    {
        var result = new uint[accessor.Count];
        if (accessor.Data is null)
        {
            return result;
        }

        for (var i = 0; i < result.Length; i++)
        {
            var at = accessor.Offset + (i * accessor.Stride);
            switch (accessor.ComponentType)
            {
                case 5121:
                    result[i] = accessor.Data[at];
                    break;
                case 5123:
                    result[i] = BitConverter.ToUInt16(accessor.Data, at);
                    break;
                case 5125:
                    result[i] = BitConverter.ToUInt32(accessor.Data, at);
                    break;
                default:
                    throw new GltfException("The indices of '" + path + "' are component type " + accessor.ComponentType + "; indices are unsigned 8, 16 or 32-bit integers.");
            }
        }

        return result;
    }

    private byte[] ViewBytes(int view)
    {
        var views = Js.Arr(_root, "bufferViews");
        if (view >= views.Count)
        {
            throw new GltfException("The model '" + _path + "' uses bufferView " + view + " and has " + views.Count + ".");
        }

        var bufferIndex = Js.Int(views[view], "buffer") ?? 0;
        if (bufferIndex >= _buffers.Length)
        {
            throw new GltfException("The bufferView " + view + " of '" + _path + "' uses buffer " + bufferIndex + ".");
        }

        var data = Buffer(bufferIndex);
        var offset = Js.Int(views[view], "byteOffset") ?? 0;
        var length = Js.Int(views[view], "byteLength") ?? 0;
        if ((long)offset + length > data.Length)
        {
            throw new GltfException("The bufferView " + view + " of '" + _path + "' runs past the end of its buffer.");
        }

        var bytes = new byte[length];
        Array.Copy(data, offset, bytes, 0, length);
        return bytes;
    }

    private static int ComponentSize(int componentType, int accessor)
    {
        switch (componentType)
        {
            case 5120:
            case 5121:
                return 1;
            case 5122:
            case 5123:
                return 2;
            case 5125:
            case Float:
                return 4;
            default:
                throw new GltfException("The accessor " + accessor + " has the component type " + componentType + ", which glTF does not define.");
        }
    }

    private byte[] ReadUri(string uri, string what)
    {
        if (uri.StartsWith("data:", StringComparison.Ordinal))
        {
            var comma = uri.IndexOf(',');
            if (comma < 0 || uri.IndexOf(";base64", StringComparison.Ordinal) < 0 || uri.IndexOf(";base64", StringComparison.Ordinal) > comma)
            {
                throw new GltfException("The data uri of " + what + " in '" + _path + "' is not base64.");
            }

            try
            {
                return Convert.FromBase64String(uri.Substring(comma + 1));
            }
            catch (FormatException)
            {
                throw new GltfException("The data uri of " + what + " in '" + _path + "' is not valid base64.");
            }
        }

        var decoded = Uri.UnescapeDataString(uri);
        var full = AssetIdentity.Normalize(_folder + decoded);
        if (_files is null)
        {
            throw new GltfException("The model '" + _path + "' reads '" + uri + "' (" + what + ") from a file beside it, which this step cannot reach.");
        }

        return _files.Read(full) ?? throw new GltfException("The model '" + _path + "' refers to '" + uri + "' (" + what + "), which does not exist beside it as '" + full + "'.");
    }

    /// <summary>The sub-asset name of each item of <paramref name="key"/>: its name when that is usable and unique, otherwise its index.</summary>
    private List<string> Names(string key, string nameKey)
    {
        var items = Js.Arr(_root, key);
        var names = new string?[items.Count];
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < items.Count; i++)
        {
            var name = Js.Str(items[i], nameKey);
            names[i] = name;
            if (name is not null)
            {
                seen[name] = seen.TryGetValue(name, out var count) ? count + 1 : 1;
            }
        }

        var result = new List<string>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var name = names[i];
            var usable = name is not null && name.Length > 0 && seen[name] == 1 && name.IndexOf('/') < 0 && name.IndexOf('\\') < 0 && AssetIdentity.Validate(name) is null;
            result.Add(usable ? name! : i.ToString(CultureInfo.InvariantCulture));
        }

        return result;
    }

    /// <summary>Checks a primitive and returns its mode, which must be triangles.</summary>
    public void CheckPrimitive(object? primitive, string meshName)
    {
        var mode = Js.Int(primitive, "mode") ?? 4;
        if (mode != 4)
        {
            throw new GltfException("The mesh '" + meshName + "' of '" + _path + "' has a primitive of mode " + mode + "; the importer takes triangle lists (mode 4).");
        }

        var attributes = Js.Obj(primitive, "attributes");
        if (attributes is null || Js.Int(attributes, "POSITION") is null)
        {
            throw new GltfException("The mesh '" + meshName + "' of '" + _path + "' has a primitive with no POSITION attribute.");
        }
    }

    /// <summary>The texture an info block (<c>baseColorTexture</c> and the like) names, or null when it names none; the texture coordinate set must be 0.</summary>
    public int? TextureOf(object? owner, string key, string material)
    {
        var info = Js.Obj(owner, key);
        if (info is null)
        {
            return null;
        }

        var texCoord = Js.Int(info, "texCoord") ?? 0;
        if (texCoord != 0)
        {
            throw new GltfException("The material '" + material + "' of '" + _path + "' reads its " + key + " from texCoord " + texCoord + "; the importer takes texture coordinate set 0 only.");
        }

        return Js.Int(info, "index") ?? throw new GltfException("The " + key + " of the material '" + material + "' in '" + _path + "' has no index.");
    }
}

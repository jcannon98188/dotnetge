using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace DotNetGE.Graphics.Assets;

/// <summary>Why baked Shader bytes could not be read.</summary>
[UnstableApi]
public sealed class ShaderFormatException : Exception
{
    /// <summary>Creates the exception.</summary>
    public ShaderFormatException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// The bytes of a baked Shader, the payload of a pack entry of kind <c>shader</c> (ADR 0009, ADR 0017). The Shader Compiler is a build-time tool, so the build (or the dev launcher, which
/// runs it in process) writes this and the runtime only reads it. All integers are little-endian. Layout: the magic <c>DGSH</c>, a version (<c>1</c>), the Variant count, then for each
/// Variant its name, its Feature count and the Features, and the SPIR-V length and bytes; every string is a 16-bit byte count and UTF-8.
/// </summary>
[UnstableApi]
public static class ShaderAssetFormat
{
    /// <summary>The kind a baked Shader has in a Content Pack.</summary>
    public const string Kind = "shader";

    private const uint Magic = 0x48534744; // "DGSH"
    private const uint Version = 1;

    /// <summary>Writes the baked bytes of <paramref name="shader"/>.</summary>
    public static byte[] Write(ShaderAsset shader)
    {
        ArgumentNullException.ThrowIfNull(shader);
        var buffer = new List<byte>();
        WriteU32(buffer, Magic);
        WriteU32(buffer, Version);
        WriteU32(buffer, (uint)shader.Variants.Count);
        foreach (var variant in shader.Variants)
        {
            WriteString(buffer, variant.Name);
            WriteU32(buffer, (uint)variant.Features.Count);
            foreach (var feature in variant.Features)
            {
                WriteString(buffer, feature);
            }

            WriteU32(buffer, (uint)variant.Spirv.Length);
            foreach (var b in variant.Spirv)
            {
                buffer.Add(b);
            }
        }

        return [.. buffer];
    }

    /// <summary>Reads baked Shader bytes.</summary>
    /// <exception cref="ShaderFormatException">The bytes are not a baked Shader of this version, or are cut short.</exception>
    public static ShaderAsset Parse(ReadOnlySpan<byte> data)
    {
        var at = 0;
        if (ReadU32(data, ref at) != Magic)
        {
            throw new ShaderFormatException("The bytes are not a baked Shader (the magic is wrong).");
        }

        var version = ReadU32(data, ref at);
        if (version != Version)
        {
            throw new ShaderFormatException($"The baked Shader is version {version} and this build reads version {Version}.");
        }

        var count = ReadU32(data, ref at);
        if (count == 0 || count > 256)
        {
            throw new ShaderFormatException($"The baked Shader holds {count} Variants; it must hold between 1 and 256.");
        }

        var variants = new List<ShaderVariantModule>((int)count);
        for (var i = 0; i < count; i++)
        {
            var name = ReadString(data, ref at);
            if (name.Length == 0)
            {
                throw new ShaderFormatException("A Variant of the baked Shader has no name.");
            }

            var featureCount = ReadU32(data, ref at);
            if (featureCount > 256)
            {
                throw new ShaderFormatException($"The Variant '{name}' needs {featureCount} Features, which is more than a Shader can declare.");
            }

            var features = new List<string>((int)featureCount);
            for (var f = 0; f < featureCount; f++)
            {
                features.Add(ReadString(data, ref at));
            }

            var length = ReadU32(data, ref at);
            if (length == 0 || length % 4 != 0 || length > data.Length - at)
            {
                throw new ShaderFormatException($"The Variant '{name}' claims a SPIR-V module of {length} bytes, which does not fit the data.");
            }

            variants.Add(new ShaderVariantModule(name, features, data.Slice(at, (int)length)));
            at += (int)length;
        }

        if (at != data.Length)
        {
            throw new ShaderFormatException($"The baked Shader has {data.Length - at} bytes after its last Variant.");
        }

        return new ShaderAsset(variants);
    }

    private static void WriteU32(List<byte> buffer, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        foreach (var b in bytes)
        {
            buffer.Add(b);
        }
    }

    private static void WriteString(List<byte> buffer, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        if (bytes.Length > ushort.MaxValue)
        {
            throw new ArgumentException("A name in a baked Shader is at most 65535 bytes.", nameof(value));
        }

        buffer.Add((byte)(bytes.Length & 0xFF));
        buffer.Add((byte)(bytes.Length >> 8));
        buffer.AddRange(bytes);
    }

    private static uint ReadU32(ReadOnlySpan<byte> data, ref int at)
    {
        if (data.Length - at < 4)
        {
            throw new ShaderFormatException("The baked Shader is cut short.");
        }

        var value = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(at, 4));
        at += 4;
        return value;
    }

    private static string ReadString(ReadOnlySpan<byte> data, ref int at)
    {
        if (data.Length - at < 2)
        {
            throw new ShaderFormatException("The baked Shader is cut short.");
        }

        var length = data[at] | (data[at + 1] << 8);
        at += 2;
        if (data.Length - at < length)
        {
            throw new ShaderFormatException("The baked Shader is cut short.");
        }

        var text = Encoding.UTF8.GetString(data.Slice(at, length));
        at += length;
        return text;
    }
}

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

namespace DotNetGE.Shaders.Compiler.Dxil;

/// <summary>One element of a stage signature, as the <c>dx.entryPoints</c> metadata and the ISG1, OSG1 and PSV0 parts describe it.</summary>
internal sealed class SigElement
{
    public string Name = string.Empty;
    public int Id;

    /// <summary>The DXIL component type: 4 i32, 5 u32, 9 f32.</summary>
    public int Component;

    /// <summary>The DXIL semantic kind: 0 arbitrary, 1 vertex id, 2 instance id, 3 position, 13 front face, 16 target, 17 depth.</summary>
    public int Kind;

    /// <summary>The DXIL interpolation mode: 0 undefined, 1 constant, 2 linear, 3 centroid, 4 noperspective, 5 noperspective centroid, 6 sample, 7 noperspective sample.</summary>
    public int Interpolation;

    public int Rows = 1;
    public int Cols;
    public int StartRow = -1;
    public int StartCol;
    public int Usage;
    public int Index;

    public bool Allocated => StartRow >= 0;
}

/// <summary>One bound resource: its class (0 SRV, 1 UAV, 2 CBV, 3 sampler), register range and kind.</summary>
internal sealed class ResourceInfo
{
    public int Class;
    public int RangeId;
    public int Space;
    public int LowerBound;
    public int Count = 1;
    public int Kind;
    public int ComponentType;
    public bool HasCounter = false;
    public LlvmType? Type;
    public string Name = string.Empty;
    public int CbufferBytes;
}

/// <summary>What the parts derived from a module need to know about it.</summary>
internal sealed class ShaderInfo
{
    /// <summary>The DXIL shader kind: 0 pixel, 1 vertex, 5 compute.</summary>
    public int Kind;
    public int Major = 6;
    public int Minor = 0;
    public string EntryName = string.Empty;
    public List<SigElement> Inputs = [];
    public List<SigElement> Outputs = [];
    public List<ResourceInfo> Resources = [];
    public int[] NumThreads = [0, 0, 0];
    public int InputScalars;
    public int OutputScalars;

    /// <summary>The ViewID dependency table: for every input scalar, the bit set of output scalars it influences.</summary>
    public UInt128[] Table = [];
}

/// <summary>The ISG1 and OSG1 parts (the program signature, "SG1" layout with a stream field).</summary>
internal static class DxilSignature
{
    public static uint SigComponent(int component) => component switch
    {
        5 => 1u,
        4 => 2u,
        9 => 3u,
        _ => 0u,
    };

    /// <summary>DXIL semantic kind to D3D_NAME.</summary>
    public static uint SystemValue(int kind) => kind switch
    {
        1 => 6,
        2 => 8,
        3 => 1,
        4 => 4,
        5 => 5,
        6 => 2,
        7 => 3,
        10 => 7,
        12 => 10,
        13 => 9,
        16 => 64,
        17 => 65,
        18 => 67,
        19 => 68,
        14 => 66,
        _ => 0,
    };

    public static byte[] Write(List<SigElement> elements, bool isInput)
    {
        var strings = new List<byte>();
        var offsets = new Dictionary<string, uint>(StringComparer.Ordinal);
        var count = elements.Count;
        var fixedSize = 8u + ((uint)count * 32);

        uint NameOffset(string name)
        {
            if (offsets.TryGetValue(name, out var existing))
            {
                return existing;
            }

            var offset = fixedSize + (uint)strings.Count;
            offsets[name] = offset;
            strings.AddRange(Encoding.ASCII.GetBytes(name));
            strings.Add(0);
            return offset;
        }

        foreach (var element in elements)
        {
            NameOffset(element.Name);
        }

        var rows = new List<uint[]>();
        foreach (var element in elements)
        {
            var register = element.Allocated ? (uint)element.StartRow : 0xFFFFFFFFu;
            var columnMask = ((1 << element.Cols) - 1) << (element.Allocated ? element.StartCol : 0);
            var usage = element.Usage;
            if (element.Allocated)
            {
                usage <<= element.StartCol;
            }

            var second = isInput ? usage & 0xF : ~usage & 0xF;
            for (var i = 0; i < Math.Max(element.Rows, 1); i++)
            {
                rows.Add([0u, NameOffset(element.Name), (uint)element.Index, SystemValue(element.Kind), SigComponent(element.Component), register, (uint)(columnMask | (second << 8)), 0u]);
                if (element.Allocated)
                {
                    register++;
                }
            }
        }

        var ordered = rows.Select((r, i) => (Row: r, Index: i)).OrderBy(t => t.Row[0]).ThenBy(t => t.Row[5]).ThenBy(t => t.Index).Select(t => t.Row).ToList();
        var stream = new MemoryStream();
        var writer = new BinaryWriter(stream);
        writer.Write((uint)rows.Count);
        writer.Write(8u);
        foreach (var row in ordered)
        {
            foreach (var word in row)
            {
                writer.Write(word);
            }
        }

        writer.Write(strings.ToArray());
        while (stream.Length % 4 != 0)
        {
            writer.Write((byte)0);
        }

        return stream.ToArray();
    }
}

/// <summary>The PSV0 part: the pipeline state validation information the runtime uses to check root signatures and stage linking.</summary>
internal static class DxilPipelineState
{
    private static int Vectors(List<SigElement> elements) => elements.Where(e => e.Allocated).Select(e => e.StartRow + e.Rows).DefaultIfEmpty(0).Max();

    public static byte[] Write(ShaderInfo info)
    {
        var stream = new MemoryStream();
        var writer = new BinaryWriter(stream);
        var strings = new List<byte> { 0 };
        var semanticIndexes = new List<uint>();

        uint AddString(string text)
        {
            var offset = (uint)strings.Count;
            strings.AddRange(Encoding.ASCII.GetBytes(text));
            strings.Add(0);
            return offset;
        }

        byte[] Element(SigElement element)
        {
            var name = element.Kind == 0 && element.Name.Length > 0 ? AddString(element.Name) : 0;
            uint[] indexes = [(uint)element.Index];
            var at = -1;
            for (var offset = 0; offset + indexes.Length <= semanticIndexes.Count && at < 0; offset++)
            {
                if (indexes.Select((v, i) => semanticIndexes[offset + i] == v).All(b => b))
                {
                    at = offset;
                }
            }

            if (at < 0)
            {
                at = semanticIndexes.Count;
                semanticIndexes.AddRange(indexes);
            }

            var bytes = new byte[16];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, name);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), (uint)at);
            bytes[8] = (byte)element.Rows;
            bytes[9] = element.Allocated ? (byte)element.StartRow : (byte)0;
            bytes[10] = (byte)(element.Cols | (element.Allocated ? (element.StartCol << 4) | 0x40 : 0));
            bytes[11] = (byte)element.Kind;
            bytes[12] = (byte)DxilSignature.SigComponent(element.Component);
            bytes[13] = (byte)element.Interpolation;
            bytes[14] = 0;
            return bytes;
        }

        var inputs = info.Inputs.Select(Element).ToList();
        var outputs = info.Outputs.Select(Element).ToList();
        var entryOffset = AddString(info.EntryName);
        var graphics = info.Kind != 5;
        var inputVectors = graphics ? Vectors(info.Inputs) : 0;
        var outputVectors = graphics ? Vectors(info.Outputs) : 0;

        writer.Write(52u);
        uint union = 0;
        if (info.Kind == 1)
        {
            union = info.Outputs.Any(e => e.Kind == 3) ? 1u : 0u;
        }
        else if (info.Kind == 0)
        {
            union = (info.Outputs.Any(e => e.Kind is 17 or 18 or 19) ? 1u : 0u) | ((info.Inputs.Any(e => e.Interpolation is 6 or 7 || e.Kind == 12) ? 1u : 0u) << 8);
        }

        writer.Write(union);
        writer.Write(0u);
        writer.Write(0u);
        writer.Write(0u);
        writer.Write(0u);
        writer.Write(0xFFFFFFFFu);
        writer.Write((uint)info.Kind);
        writer.Write((uint)(info.Inputs.Count | (info.Outputs.Count << 8) | (inputVectors << 24)));
        writer.Write((uint)outputVectors);
        writer.Write((uint)info.NumThreads[0]);
        writer.Write((uint)info.NumThreads[1]);
        writer.Write((uint)info.NumThreads[2]);
        writer.Write(entryOffset);

        // Resources in DXC's PSV order: CBV, sampler, SRV, UAV.
        var list = new List<uint[]>();
        foreach (var resourceClass in new[] { 2, 3, 0, 1 })
        {
            foreach (var resource in info.Resources.Where(r => r.Class == resourceClass))
            {
                var upper = resource.Count <= 0 ? 0xFFFFFFFFu : (uint)(resource.LowerBound + resource.Count - 1);
                uint type = resourceClass switch
                {
                    0 => resource.Kind == 11 ? 4u : resource.Kind == 12 ? 5u : 3u,
                    1 => resource.Kind == 11 ? 7u : resource.Kind == 12 ? (resource.HasCounter ? 9u : 8u) : 6u,
                    2 => 2u,
                    _ => 1u,
                };
                list.Add([type, (uint)resource.Space, (uint)resource.LowerBound, upper, resourceClass switch { 2 => 13u, 3 => 14u, _ => (uint)resource.Kind }, 0u]);
            }
        }

        writer.Write((uint)list.Count);
        if (list.Count > 0)
        {
            writer.Write(24u);
            foreach (var row in list)
            {
                foreach (var word in row)
                {
                    writer.Write(word);
                }
            }
        }

        writer.Write((uint)((strings.Count + 3) & ~3));
        writer.Write(strings.ToArray());
        for (var i = strings.Count; i % 4 != 0; i++)
        {
            writer.Write((byte)0);
        }

        writer.Write((uint)semanticIndexes.Count);
        foreach (var index in semanticIndexes)
        {
            writer.Write(index);
        }

        if (info.Inputs.Count + info.Outputs.Count > 0)
        {
            writer.Write(16u);
            foreach (var bytes in inputs)
            {
                writer.Write(bytes);
            }

            foreach (var bytes in outputs)
            {
                writer.Write(bytes);
            }
        }

        // The ViewID tables: the serialized view-id state minus its (#inputs, #outputs) header. The metadata form counts real scalars; the PSV form pads
        // to whole vectors, so rows beyond the inputs stay zero.
        if (graphics && inputVectors > 0 && outputVectors > 0)
        {
            var dwords = (outputVectors + 7) >> 3;
            var table = new uint[dwords * inputVectors * 4];
            for (var i = 0; i < info.InputScalars; i++)
            {
                for (var k = 0; k < dwords && k * 32 < info.OutputScalars; k++)
                {
                    table[(i * dwords) + k] = (uint)(info.Table[i] >> (32 * k));
                }
            }

            foreach (var word in table)
            {
                writer.Write(word);
            }
        }

        return stream.ToArray();
    }

    /// <summary>The serialized ViewID state, the array in the <c>dx.viewIdState</c> metadata.</summary>
    public static List<long> ViewIdState(ShaderInfo info)
    {
        var state = new List<long> { info.InputScalars, info.OutputScalars };
        var dwords = (info.OutputScalars + 31) / 32;
        for (var i = 0; i < info.InputScalars; i++)
        {
            for (var k = 0; k < dwords; k++)
            {
                state.Add((uint)(info.Table[i] >> (32 * k)));
            }
        }

        return state;
    }
}

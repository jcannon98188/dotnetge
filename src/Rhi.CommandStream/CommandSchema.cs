using System;
using System.Collections.Generic;

namespace DotNetGE.Rhi.CommandStream;

/// <summary>The wire type of one payload field.</summary>
public enum FieldKind
{
    /// <summary>One 32-bit word.</summary>
    U32,

    /// <summary>Two words, low word first (a handle crosses unchanged).</summary>
    U64,

    /// <summary>One word holding IEEE-754 single bits.</summary>
    F32,

    /// <summary>A word with the byte length, then UTF-8 bytes padded to a word boundary.</summary>
    Utf8,

    /// <summary>A word with the byte length, then the bytes padded to a word boundary.</summary>
    Bytes,

    /// <summary>A word with the element count, then that many words.</summary>
    U32Array,

    /// <summary>A word with the element count, then that many two-word elements.</summary>
    U64Array,

    /// <summary>A word with the element count, then that many single-precision words.</summary>
    F32Array,
}

/// <summary>One named payload field of a record.</summary>
public readonly record struct FieldSpec(string Name, FieldKind Kind);

/// <summary>The payload layout of one opcode: an ordered list of named, typed fields.</summary>
public sealed class CommandSpec
{
    internal CommandSpec(Opcode opcode, params FieldSpec[] fields)
    {
        Opcode = opcode;
        Name = opcode.ToString();
        Fields = fields;
    }

    /// <summary>The opcode.</summary>
    public Opcode Opcode { get; }

    /// <summary>The opcode's name, as dumps and test failures print it.</summary>
    public string Name { get; }

    /// <summary>The payload fields in wire order.</summary>
    public IReadOnlyList<FieldSpec> Fields { get; }

    /// <summary>Index of the field called <paramref name="name"/>, or -1.</summary>
    public int IndexOf(string name)
    {
        for (var i = 0; i < Fields.Count; i++)
        {
            if (string.Equals(Fields[i].Name, name, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }
}

/// <summary>
/// The single source of the Command Stream layout (ADR 0021): the writer checks every field against it and the decoder reads by it.
/// Handwritten for now; the browser Backend ticket replaces this table with an attributed schema that generates the encoder, the
/// decoder and the JS dispatch from the same declaration, and this table's layout is the contract that generator must reproduce.
/// </summary>
public static class CommandSchema
{
    private static readonly CommandSpec[] Specs =
    [
        Spec(Opcode.CreateBuffer, ("buffer", FieldKind.U64), ("size", FieldKind.U64), ("usage", FieldKind.U32), ("label", FieldKind.Utf8)),
        Spec(Opcode.DestroyBuffer, ("buffer", FieldKind.U64)),
        Spec(Opcode.CreateTexture, ("texture", FieldKind.U64), ("width", FieldKind.U32), ("height", FieldKind.U32), ("depthOrLayers", FieldKind.U32), ("mipLevels", FieldKind.U32), ("format", FieldKind.U32), ("usage", FieldKind.U32), ("label", FieldKind.Utf8)),
        Spec(Opcode.DestroyTexture, ("texture", FieldKind.U64)),
        Spec(Opcode.CreateSampler, ("sampler", FieldKind.U64), ("addressModeU", FieldKind.U32), ("addressModeV", FieldKind.U32), ("addressModeW", FieldKind.U32), ("magFilter", FieldKind.U32), ("minFilter", FieldKind.U32), ("mipmapFilter", FieldKind.U32), ("label", FieldKind.Utf8)),
        Spec(Opcode.DestroySampler, ("sampler", FieldKind.U64)),
        Spec(Opcode.CreateShaderModule, ("module", FieldKind.U64), ("format", FieldKind.U32), ("code", FieldKind.Bytes), ("label", FieldKind.Utf8)),
        Spec(Opcode.DestroyShaderModule, ("module", FieldKind.U64)),

        // entries: five u64 per entry: binding, visibility, kind, hasDynamicOffset, minBindingSize.
        Spec(Opcode.CreateBindGroupLayout, ("layout", FieldKind.U64), ("entries", FieldKind.U64Array), ("label", FieldKind.Utf8)),
        Spec(Opcode.DestroyBindGroupLayout, ("layout", FieldKind.U64)),
        Spec(Opcode.CreatePipelineLayout, ("layout", FieldKind.U64), ("bindGroupLayouts", FieldKind.U64Array), ("label", FieldKind.Utf8)),
        Spec(Opcode.DestroyPipelineLayout, ("layout", FieldKind.U64)),

        // entries: five u64 per entry: binding, resourceKind, resource handle, offset, size.
        Spec(Opcode.CreateBindGroup, ("group", FieldKind.U64), ("layout", FieldKind.U64), ("entries", FieldKind.U64Array), ("label", FieldKind.Utf8)),
        Spec(Opcode.DestroyBindGroup, ("group", FieldKind.U64)),

        // vertexBuffers: one stride per buffer slot. vertexAttributes: four u32 per attribute: slot, format, offset, shader location.
        Spec(Opcode.CreateRenderPipeline, ("pipeline", FieldKind.U64), ("layout", FieldKind.U64), ("vertexModule", FieldKind.U64), ("vertexEntry", FieldKind.Utf8), ("fragmentModule", FieldKind.U64), ("fragmentEntry", FieldKind.Utf8), ("colorFormats", FieldKind.U32Array), ("depthFormat", FieldKind.U32), ("topology", FieldKind.U32), ("vertexBuffers", FieldKind.U64Array), ("vertexAttributes", FieldKind.U32Array), ("label", FieldKind.Utf8)),
        Spec(Opcode.DestroyRenderPipeline, ("pipeline", FieldKind.U64)),
        Spec(Opcode.CreateComputePipeline, ("pipeline", FieldKind.U64), ("layout", FieldKind.U64), ("module", FieldKind.U64), ("entry", FieldKind.Utf8), ("label", FieldKind.Utf8)),
        Spec(Opcode.DestroyComputePipeline, ("pipeline", FieldKind.U64)),
        Spec(Opcode.WriteBuffer, ("buffer", FieldKind.U64), ("offset", FieldKind.U64), ("data", FieldKind.Bytes)),
        Spec(Opcode.WriteTexture, ("texture", FieldKind.U64), ("mipLevel", FieldKind.U32), ("originX", FieldKind.U32), ("originY", FieldKind.U32), ("width", FieldKind.U32), ("height", FieldKind.U32), ("bytesPerRow", FieldKind.U32), ("data", FieldKind.Bytes)),

        // A readback carries a destination arena offset and a request id on the wire (ADR 0021); the null Backend keeps only the request id, which is the
        // order of requests within the Frame.
        Spec(Opcode.ReadBuffer, ("buffer", FieldKind.U64), ("offset", FieldKind.U64), ("size", FieldKind.U64), ("requestId", FieldKind.U32)),
        Spec(Opcode.ReadTexture, ("texture", FieldKind.U64), ("mipLevel", FieldKind.U32), ("size", FieldKind.U64), ("requestId", FieldKind.U32)),

        // colorOps: two u32 per attachment: load op, store op. clearColors: four floats per attachment.
        Spec(Opcode.BeginRenderPass, ("label", FieldKind.Utf8), ("colorTextures", FieldKind.U64Array), ("colorOps", FieldKind.U32Array), ("clearColors", FieldKind.F32Array), ("depthTexture", FieldKind.U64), ("depthLoadOp", FieldKind.U32), ("depthStoreOp", FieldKind.U32), ("depthClear", FieldKind.F32)),
        Spec(Opcode.EndRenderPass),
        Spec(Opcode.BeginComputePass, ("label", FieldKind.Utf8)),
        Spec(Opcode.EndComputePass),
        Spec(Opcode.SetPipeline, ("pipeline", FieldKind.U64)),
        Spec(Opcode.SetBindGroup, ("index", FieldKind.U32), ("group", FieldKind.U64), ("dynamicOffsets", FieldKind.U32Array)),
        Spec(Opcode.SetVertexBuffer, ("slot", FieldKind.U32), ("buffer", FieldKind.U64), ("offset", FieldKind.U64), ("size", FieldKind.U64)),
        Spec(Opcode.SetIndexBuffer, ("buffer", FieldKind.U64), ("format", FieldKind.U32), ("offset", FieldKind.U64), ("size", FieldKind.U64)),
        Spec(Opcode.Draw, ("vertexCount", FieldKind.U32), ("instanceCount", FieldKind.U32), ("firstVertex", FieldKind.U32), ("firstInstance", FieldKind.U32)),

        // baseVertex is a signed value carried as its two's-complement word.
        Spec(Opcode.DrawIndexed, ("indexCount", FieldKind.U32), ("instanceCount", FieldKind.U32), ("firstIndex", FieldKind.U32), ("baseVertex", FieldKind.U32), ("firstInstance", FieldKind.U32)),
        Spec(Opcode.Dispatch, ("x", FieldKind.U32), ("y", FieldKind.U32), ("z", FieldKind.U32)),
        Spec(Opcode.CopyBufferToBuffer, ("source", FieldKind.U64), ("sourceOffset", FieldKind.U64), ("destination", FieldKind.U64), ("destinationOffset", FieldKind.U64), ("size", FieldKind.U64)),
    ];

    private static readonly Dictionary<Opcode, CommandSpec> ByOpcode = Index();

    /// <summary>Every opcode's layout.</summary>
    public static IReadOnlyList<CommandSpec> All => Specs;

    /// <summary>Looks up an opcode's layout; false for a number that is not an opcode.</summary>
    public static bool TryGet(ushort opcode, out CommandSpec spec)
    {
        if (ByOpcode.TryGetValue((Opcode)opcode, out var found))
        {
            spec = found;
            return true;
        }

        spec = null!;
        return false;
    }

    /// <summary>Looks up an opcode's layout.</summary>
    public static CommandSpec Get(Opcode opcode) =>
        ByOpcode.TryGetValue(opcode, out var spec) ? spec : throw new ArgumentOutOfRangeException(nameof(opcode), opcode, "Not a Command Stream opcode.");

    private static CommandSpec Spec(Opcode opcode, params (string Name, FieldKind Kind)[] fields)
    {
        var specs = new FieldSpec[fields.Length];
        for (var i = 0; i < fields.Length; i++)
        {
            specs[i] = new FieldSpec(fields[i].Name, fields[i].Kind);
        }

        return new CommandSpec(opcode, specs);
    }

    private static Dictionary<Opcode, CommandSpec> Index()
    {
        var map = new Dictionary<Opcode, CommandSpec>();
        foreach (var spec in Specs)
        {
            map.Add(spec.Opcode, spec);
        }

        return map;
    }
}

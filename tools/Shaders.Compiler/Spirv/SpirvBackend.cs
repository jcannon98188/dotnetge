using System;
using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Shaders.Compiler;

/// <summary>Options of the SPIR-V backend.</summary>
public sealed class SpirvOptions
{
    /// <summary>The SPIR-V minor version (1.3 by default: Vulkan 1.1, StorageBuffer in core). Only 3 to 5 are supported.</summary>
    public int MinorVersion { get; init; } = 3;
}

/// <summary>The outcome of emitting one module to SPIR-V.</summary>
public sealed class SpirvResult
{
    internal SpirvResult(IReadOnlyList<ShaderDiagnostic> diagnostics, uint[]? words)
    {
        Diagnostics = diagnostics;
        Words = words;
    }

    /// <summary>True when the module was emitted (no error diagnostics).</summary>
    public bool Succeeded => Words is not null;

    /// <summary>Every diagnostic reported, 7xxx for a construct the backend does not lower.</summary>
    public IReadOnlyList<ShaderDiagnostic> Diagnostics { get; }

    /// <summary>The module's 32-bit words including the header; <c>null</c> when rejected.</summary>
    public uint[]? Words { get; }

    /// <summary>The module as little-endian bytes, as <c>vkCreateShaderModule</c> and <c>spirv-val</c> read it; <c>null</c> when rejected.</summary>
    public byte[]? ToBytes()
    {
        if (Words is null)
        {
            return null;
        }

        var bytes = new byte[Words.Length * 4];
        for (var i = 0; i < Words.Length; i++)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), Words[i]);
        }

        return bytes;
    }
}

/// <summary>
/// The SPIR-V backend (ADR 0009): lowers the typed IR of one accepted Variant to one SPIR-V module holding every entry point. Logical addressing,
/// GLSL450 memory model, structured control flow, Vulkan-style resource and IO decorations. Constructs that have no lowering are reported as
/// <c>WGSL7xxx</c> errors instead of being emitted wrongly.
/// </summary>
public static class SpirvBackend
{
    /// <summary>Emits the module.</summary>
    public static SpirvResult Emit(IrModule module, SpirvOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(module);
        options ??= new SpirvOptions();
        if (options.MinorVersion is < 3 or > 5)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "The SPIR-V minor version must be 3, 4 or 5.");
        }

        var bag = new DiagnosticBag();
        var emitter = new SpirvEmitter(module, bag, options);
        var words = emitter.Run();
        return new SpirvResult(bag.Items, bag.HasErrors ? null : words);
    }
}

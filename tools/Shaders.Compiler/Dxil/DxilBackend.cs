using System;
using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Shaders.Compiler;

/// <summary>Options of the DXIL backend.</summary>
public sealed class DxilOptions
{
    /// <summary>The DXIL shader model minor version; V1 emits shader model 6.0 (DXIL 1.0), the baseline every D3D12 device with the DXIL runtime accepts.</summary>
    public int ShaderModelMinor { get; init; }
}

/// <summary>One compiled entry point: its name, stage and the signed DXIL container (<c>DXBC</c> container holding the <c>DXIL</c> part) the D3D12 runtime loads.</summary>
public sealed class DxilShader
{
    internal DxilShader(string name, ShaderStage stage, byte[] container)
    {
        Name = name;
        Stage = stage;
        Container = container;
    }

    /// <summary>The entry point name.</summary>
    public string Name { get; }

    /// <summary>The stage.</summary>
    public ShaderStage Stage { get; }

    /// <summary>The validated, signed container bytes (the validator's hash is in place, so no signing step is needed).</summary>
    public byte[] Container { get; }
}

/// <summary>The outcome of emitting one module to DXIL: one container per entry point.</summary>
public sealed class DxilResult
{
    internal DxilResult(IReadOnlyList<ShaderDiagnostic> diagnostics, IReadOnlyList<DxilShader>? shaders)
    {
        Diagnostics = diagnostics;
        Shaders = shaders ?? [];
        Succeeded = shaders is not null;
    }

    /// <summary>True when every entry point was emitted (no error diagnostics).</summary>
    public bool Succeeded { get; }

    /// <summary>Every diagnostic reported, 7xxx for a construct the backend does not lower.</summary>
    public IReadOnlyList<ShaderDiagnostic> Diagnostics { get; }

    /// <summary>The compiled entry points in declaration order; empty when rejected.</summary>
    public IReadOnlyList<DxilShader> Shaders { get; }
}

/// <summary>
/// The managed DXIL backend (ADR 0009): lowers the typed IR of one accepted Variant to DXIL for shader model 6.0, one signed container per entry point,
/// without calling the DirectX Shader Compiler. The LLVM 3.7 bitcode, the signatures, the pipeline state validation part and the container hash are all
/// produced here; the DXC validator accepts the result. Constructs that have no lowering are reported as <c>WGSL7xxx</c> errors instead of being emitted wrongly.
/// </summary>
public static class DxilBackend
{
    /// <summary>Emits the module.</summary>
    public static DxilResult Emit(IrModule module, DxilOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(module);
        options ??= new DxilOptions();
        if (options.ShaderModelMinor != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Only shader model 6.0 is supported.");
        }

        var bag = new DiagnosticBag();
        var shaders = new List<DxilShader>();
        foreach (var entry in module.EntryPoints)
        {
            var emitter = new DxilEmitter(module, bag, entry);
            var shader = emitter.Run();
            if (shader is not null)
            {
                shaders.Add(shader);
            }
        }

        return new DxilResult(bag.Items, bag.HasErrors ? null : shaders);
    }
}

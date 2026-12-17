using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Rhi;
using DotNetGE.Rhi.D3D12;
using DotNetGE.Shaders.Compiler;

namespace DotNetGE.FrameBench;

/// <summary>The engine's WGSL compiled by our own Shader Compiler to the SPIR-V or DXIL a Backend consumes (ADR 0009), once for each shader and format, so scene set-up is not repeated.</summary>
public static class ShaderCache
{
    private static readonly Dictionary<string, byte[]> s_modules = new(StringComparer.Ordinal);

    /// <summary>The descriptor of <paramref name="wgsl"/> for <paramref name="device"/>'s Backend. <paramref name="name"/> keys the cache and labels diagnostics.</summary>
    public static ShaderModuleDescriptor Descriptor(Device device, string name, string wgsl, string label) => new(device.ShaderFormat, Module(name, wgsl, device.ShaderFormat), label);

    /// <summary>The module of <paramref name="wgsl"/> in <paramref name="format"/>; fails with the compiler's diagnostics when it does not compile.</summary>
    public static byte[] Module(string name, string wgsl, ShaderFormat format)
    {
        var key = name + "/" + format;
        lock (s_modules)
        {
            if (s_modules.TryGetValue(key, out var cached))
            {
                return cached;
            }

            var compiled = WgslCompiler.Compile(wgsl);
            if (!compiled.Succeeded)
            {
                throw new InvalidOperationException($"{name} does not compile: {Describe(compiled.Diagnostics)}");
            }

            if (format == ShaderFormat.Dxil)
            {
                var dxil = DxilBackend.Emit(compiled.Module!);
                if (!dxil.Succeeded)
                {
                    throw new InvalidOperationException($"{name} does not lower to DXIL: {Describe(dxil.Diagnostics)}");
                }

                return s_modules[key] = DxilModule.Pack([.. dxil.Shaders.Select(s => (s.Name, s.Container))]);
            }

            var spirv = SpirvBackend.Emit(compiled.Module!);
            if (!spirv.Succeeded)
            {
                throw new InvalidOperationException($"{name} does not lower to SPIR-V: {Describe(spirv.Diagnostics)}");
            }

            return s_modules[key] = spirv.ToBytes()!;
        }
    }

    private static string Describe(IReadOnlyList<ShaderDiagnostic> diagnostics) => string.Join(" | ", diagnostics.Select(d => d.ToString()));
}

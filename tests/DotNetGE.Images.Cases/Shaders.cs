using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DotNetGE.Rhi;
using DotNetGE.Rhi.D3D12;
using DotNetGE.Shaders.Compiler;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>The WGSL the image Cases draw with, compiled by our own Shader Compiler to the SPIR-V the Vulkan Backend consumes (ADR 0009).</summary>
internal static class Shaders
{
    private static readonly Dictionary<string, byte[]> s_spirv = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, byte[]> s_dxil = new(StringComparer.Ordinal);

    /// <summary>The text of <c>shaders/&lt;file&gt;</c>.</summary>
    public static string Source(string file) => File.ReadAllText(Path.Combine(ImageRepo.Project, "shaders", file));

    /// <summary>The path of <c>shaders/&lt;file&gt;</c>, for a tool that reads the file itself.</summary>
    public static string PathOf(string file) => Path.Combine(ImageRepo.Project, "shaders", file);

    /// <summary>Compiles <c>shaders/&lt;file&gt;</c> to SPIR-V with our Shader Compiler; fails the Case with the compiler's diagnostics when it does not.</summary>
    public static byte[] Spirv(string file)
    {
        lock (s_spirv)
        {
            if (s_spirv.TryGetValue(file, out var cached))
            {
                return cached;
            }

            var compiled = WgslCompiler.Compile(Source(file));
            if (!compiled.Succeeded)
            {
                throw new CaseAssertionException($"{file} does not compile: {Describe(compiled.Diagnostics)}");
            }

            var emitted = SpirvBackend.Emit(compiled.Module!);
            if (!emitted.Succeeded)
            {
                throw new CaseAssertionException($"{file} does not lower to SPIR-V: {Describe(emitted.Diagnostics)}");
            }

            return s_spirv[file] = emitted.ToBytes()!;
        }
    }

    /// <summary>
    /// The module of <c>shaders/&lt;file&gt;</c> in the format a Backend consumes: SPIR-V, or the DXIL the managed DXIL backend emits for each entry point packed in the D3D12 Backend's
    /// blob layout (ADR 0009).
    /// </summary>
    public static byte[] Module(string file, ShaderFormat format) => format == ShaderFormat.Dxil ? Dxil(file) : Spirv(file);

    /// <summary>Compiles <c>shaders/&lt;file&gt;</c> to one DXIL container per entry point with our DXIL backend and packs them; fails the Case with the diagnostics when it does not.</summary>
    public static byte[] Dxil(string file)
    {
        lock (s_dxil)
        {
            if (s_dxil.TryGetValue(file, out var cached))
            {
                return cached;
            }

            var compiled = WgslCompiler.Compile(Source(file));
            if (!compiled.Succeeded)
            {
                throw new CaseAssertionException($"{file} does not compile: {Describe(compiled.Diagnostics)}");
            }

            var emitted = DxilBackend.Emit(compiled.Module!);
            if (!emitted.Succeeded)
            {
                throw new CaseAssertionException($"{file} does not lower to DXIL: {Describe(emitted.Diagnostics)}");
            }

            return s_dxil[file] = DxilModule.Pack([.. emitted.Shaders.Select(s => (s.Name, s.Container))]);
        }
    }

    /// <summary>The module of WGSL that an engine library carries as text, in the format a Backend consumes: SPIR-V, or packed DXIL (ADR 0009). <paramref name="name"/> keys the cache and labels diagnostics.</summary>
    public static byte[] ModuleOf(string name, string wgsl, ShaderFormat format)
    {
        if (format != ShaderFormat.Dxil)
        {
            return SpirvOf(name, wgsl);
        }

        lock (s_dxil)
        {
            if (s_dxil.TryGetValue(name, out var cached))
            {
                return cached;
            }

            var compiled = WgslCompiler.Compile(wgsl);
            if (!compiled.Succeeded)
            {
                throw new CaseAssertionException($"{name} does not compile: {Describe(compiled.Diagnostics)}");
            }

            var emitted = DxilBackend.Emit(compiled.Module!);
            if (!emitted.Succeeded)
            {
                throw new CaseAssertionException($"{name} does not lower to DXIL: {Describe(emitted.Diagnostics)}");
            }

            return s_dxil[name] = DxilModule.Pack([.. emitted.Shaders.Select(s => (s.Name, s.Container))]);
        }
    }

    /// <summary>The descriptor of WGSL that an engine library carries as text, in the format <paramref name="device"/>'s Backend consumes (see <see cref="ModuleOf"/>).</summary>
    public static ShaderModuleDescriptor Descriptor(Device device, string name, string wgsl, string label) => new(device.ShaderFormat, ModuleOf(name, wgsl, device.ShaderFormat), label);

    /// <summary>Compiles WGSL that an engine library carries as text (the 2D Renderer's sprite shader) with our Shader Compiler; <paramref name="name"/> only labels the diagnostics.</summary>
    public static byte[] SpirvOf(string name, string wgsl)
    {
        lock (s_spirv)
        {
            if (s_spirv.TryGetValue(name, out var cached))
            {
                return cached;
            }

            var compiled = WgslCompiler.Compile(wgsl);
            if (!compiled.Succeeded)
            {
                throw new CaseAssertionException($"{name} does not compile: {Describe(compiled.Diagnostics)}");
            }

            var emitted = SpirvBackend.Emit(compiled.Module!);
            if (!emitted.Succeeded)
            {
                throw new CaseAssertionException($"{name} does not lower to SPIR-V: {Describe(emitted.Diagnostics)}");
            }

            return s_spirv[name] = emitted.ToBytes()!;
        }
    }

    private static string Describe(IReadOnlyList<ShaderDiagnostic> diagnostics) => string.Join(" | ", diagnostics.Select(d => d.ToString()));
}

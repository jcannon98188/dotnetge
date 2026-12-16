using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DotNetGE.Shaders.Compiler;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>The WGSL the image Cases draw with, compiled by our own Shader Compiler to the SPIR-V the Vulkan Backend consumes (ADR 0009).</summary>
internal static class Shaders
{
    private static readonly Dictionary<string, byte[]> s_spirv = new(StringComparer.Ordinal);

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

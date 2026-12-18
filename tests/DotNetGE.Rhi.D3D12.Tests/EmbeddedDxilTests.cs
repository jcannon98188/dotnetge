using System;
using System.IO;
using System.Linq;
using DotNetGE.Shaders.Compiler;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Rhi.D3D12.Tests;

/// <summary>
/// The Conformance Suite embeds the DXIL the managed DXIL backend emitted for its WGSL modules (<c>src/Conformance.Rhi/Shaders/*.dxil</c>, packed into <c>DxilModules.g.cs</c>
/// by <c>embed-dxil.mjs</c>), because the engine cannot compile shaders at run time. These tests recompile the WGSL and fail when a file drifts from what the compiler
/// emits today. <c>DOTNETGE_REWRITE_DXIL=1</c> rewrites the files instead; then run <c>node embed-dxil.mjs</c> in that folder.
/// </summary>
[TestClass]
public sealed class EmbeddedDxilTests
{
    [TestMethod]
    [DataRow("Basic")]
    [DataRow("Compute")]
    [DataRow("State")]
    [DataRow("Instance")]
    public void The_embedded_DXIL_is_what_the_DXIL_backend_emits_for_the_WGSL(string module)
    {
        var folder = ShadersFolder();
        var compiled = WgslCompiler.Compile(File.ReadAllText(Path.Combine(folder, module + ".wgsl")));
        Assert.IsTrue(compiled.Succeeded, string.Join("; ", compiled.Diagnostics));
        var emitted = DxilBackend.Emit(compiled.Module!);
        Assert.IsTrue(emitted.Succeeded, string.Join("; ", emitted.Diagnostics));
        var rewrite = Environment.GetEnvironmentVariable("DOTNETGE_REWRITE_DXIL") == "1";

        foreach (var shader in emitted.Shaders)
        {
            var path = Path.Combine(folder, $"{module}.{shader.Name}.dxil");
            if (rewrite)
            {
                File.WriteAllBytes(path, shader.Container);
                continue;
            }

            Assert.IsTrue(File.Exists(path), $"{path} is missing; run with DOTNETGE_REWRITE_DXIL=1");
            CollectionAssert.AreEqual(File.ReadAllBytes(path), shader.Container, $"{module}.{shader.Name}.dxil drifted from the DXIL backend's output; run with DOTNETGE_REWRITE_DXIL=1 and then node embed-dxil.mjs");
        }
    }

    [TestMethod]
    public void Every_embedded_DXIL_file_belongs_to_an_entry_point_of_its_WGSL()
    {
        var folder = ShadersFolder();
        foreach (var file in Directory.GetFiles(folder, "*.dxil"))
        {
            var parts = Path.GetFileNameWithoutExtension(file).Split('.');
            Assert.AreEqual(2, parts.Length, file);
            var compiled = WgslCompiler.Compile(File.ReadAllText(Path.Combine(folder, parts[0] + ".wgsl")));
            Assert.IsTrue(compiled.Succeeded);
            var emitted = DxilBackend.Emit(compiled.Module!);
            Assert.IsTrue(emitted.Shaders.Any(s => s.Name == parts[1]), $"{file} has no matching entry point");
        }
    }

    private static string ShadersFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DotNetGE.slnx")))
            {
                return Path.Combine(dir.FullName, "src", "Conformance.Rhi", "Shaders");
            }
        }

        throw new InvalidOperationException("The repository root (DotNetGE.slnx) was not found above " + AppContext.BaseDirectory);
    }
}

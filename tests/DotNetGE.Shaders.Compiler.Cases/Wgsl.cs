using System;
using System.Linq;
using DotNetGE.Shaders.Compiler;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>Case helpers: compile WGSL through the public front-end and assert the verdict and the named diagnostics.</summary>
internal static class Wgsl
{
    public static CompileResult Compile(string source) => WgslCompiler.Compile(source);

    /// <summary>The Shader is accepted; on failure the message lists the diagnostics that rejected it.</summary>
    public static CompileResult Accepts(string source)
    {
        var result = Compile(source);
        Assert.True(result.Succeeded, "expected the Shader to be accepted but it was rejected:\n" + Describe(result) + "\n--- source ---\n" + source);
        Assert.NotNull(result.Module);
        return result;
    }

    /// <summary>The Shader is rejected and one of its errors carries the stable <paramref name="name"/>.</summary>
    public static CompileResult Rejects(string source, string name)
    {
        var result = Compile(source);
        Assert.False(result.Succeeded, "expected the Shader to be rejected with " + name + " but it was accepted:\n" + source);
        Assert.True(result.Diagnostics.Any(d => d.Name == name), "expected a diagnostic named " + name + " but got:\n" + Describe(result) + "\n--- source ---\n" + source);
        return result;
    }

    public static string Describe(CompileResult result) => string.Join("\n", result.Diagnostics.Select(d => d.ToString()));

    /// <summary>Wraps statements in a compute entry point.</summary>
    public static string InMain(string body, string module = "") => module + "\n@compute @workgroup_size(1) fn main() {\n" + body + "\n}\n";
}

using System.Collections.Generic;
using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>Case helpers for the build layer: run <see cref="ShaderBuilder"/> and assert the verdict and the named diagnostics.</summary>
internal static class Shaders
{
    public static ShaderBuildResult Build(string name, string source, IReadOnlyDictionary<string, string>? imports = null, IReadOnlyCollection<string>? backendFeatures = null)
    {
        var options = new ShaderBuildOptions
        {
            Imports = imports is null ? null : path => imports.TryGetValue(path, out var text) ? text : null,
            BackendFeatures = backendFeatures,
        };
        return ShaderBuilder.Build(name, source, options);
    }

    /// <summary>The Shader builds; on failure the message lists the diagnostics.</summary>
    public static ShaderBuildResult Builds(string name, string source, IReadOnlyDictionary<string, string>? imports = null, IReadOnlyCollection<string>? backendFeatures = null)
    {
        var result = Build(name, source, imports, backendFeatures);
        Assert.True(result.Succeeded, "expected the Shader to build but it failed:\n" + Describe(result) + "\n--- source ---\n" + source);
        return result;
    }

    /// <summary>The Shader fails to build and one of its errors carries the stable <paramref name="diagnostic"/> name.</summary>
    public static ShaderBuildResult Fails(string name, string source, string diagnostic, IReadOnlyDictionary<string, string>? imports = null, IReadOnlyCollection<string>? backendFeatures = null)
    {
        var result = Build(name, source, imports, backendFeatures);
        Assert.False(result.Succeeded, "expected the Shader to fail with " + diagnostic + " but it built:\n" + source);
        Assert.True(result.Diagnostics.Any(d => d.Name == diagnostic), "expected a diagnostic named " + diagnostic + " but got:\n" + Describe(result) + "\n--- source ---\n" + source);
        return result;
    }

    public static string Describe(ShaderBuildResult result) => string.Join("\n", result.Diagnostics.Select(d => d.ToString()));
}

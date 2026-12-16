using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DotNetGE.Core.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CrateDash.Tests;

/// <summary>
/// Builds the Crate Dash Game Module from its own source files the way a developer's build does (ADR 0004): Roslyn compiles the Game's Components and rules against the engine, the
/// Component, System, Input Actions and Net Message generators write the registries, and the assembly lands on disk, where the dev launcher hosts it. Writing a new build to the same
/// path replaces the module being hosted. The Game assembly the tests reference is left out of the compilation, so the module's types are the module's own.
/// </summary>
internal static class GameModuleBuilder
{
    /// <summary>The source files of the Game that make up its module: the rules and what they work on. The host that joins them to a machine is not part of the module.</summary>
    public static readonly string[] ModuleFiles = ["Components.cs", "CrateRules.cs"];

    public static string GameSourceDirectory => Path.Combine(CorpusRoot.Find(), "samples", "CrateDash", "CrateDash.Game");

    /// <summary>The text of one of the Game's own source files.</summary>
    public static string ReadGameSource(string file) => File.ReadAllText(Path.Combine(GameSourceDirectory, file));

    /// <summary>Compiles <paramref name="sources"/> into the module assembly <c>CrateDash</c> at <paramref name="path"/>.</summary>
    public static void Build(string path, IEnumerable<string> sources)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(p => !IsGameAssembly(p))
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToList();
        var compilation = CSharpCompilation.Create(
            "CrateDash",
            sources.Select(s => CSharpSyntaxTree.ParseText(s)),
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            new ComponentGenerator().AsSourceGenerator(),
            new SystemGenerator().AsSourceGenerator(),
            new InputActionsGenerator().AsSourceGenerator(),
            new NetMessageGenerator().AsSourceGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var generatorDiagnostics);
        var errors = generatorDiagnostics.Concat(generated.GetDiagnostics()).Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException("The Game module does not compile:\n" + string.Join("\n", errors));
        }

        using var stream = new MemoryStream();
        var result = generated.Emit(stream);
        if (!result.Success)
        {
            throw new InvalidOperationException("The Game module does not emit:\n" + string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, stream.ToArray());
    }

    private static bool IsGameAssembly(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        return name is "CrateDash" or "CrateDash.Cases";
    }
}

/// <summary>Finds the repository root from where the tests run.</summary>
internal static class CorpusRoot
{
    public static string Find()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DotNetGE.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("DotNetGE.slnx was not found above " + AppContext.BaseDirectory);
    }
}

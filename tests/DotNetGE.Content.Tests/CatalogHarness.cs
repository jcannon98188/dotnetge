using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using DotNetGE.Core.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Tests.Content;

/// <summary>A content file as the build hands it to the catalog generator: an AdditionalFile with a path and text.</summary>
internal sealed class ContentFile : AdditionalText
{
    private readonly SourceText _text;

    public ContentFile(string path, string text = "")
    {
        Path = path;
        _text = SourceText.From(text);
    }

    public override string Path { get; }

    public override SourceText GetText(CancellationToken cancellationToken = default) => _text;
}

/// <summary>The MSBuild properties the generator reads, as the analyzer config global options.</summary>
internal sealed class FixedOptions : AnalyzerConfigOptionsProvider
{
    private readonly Dictionary<string, string> _global;

    public FixedOptions(string? contentRoot, string? rootNamespace)
    {
        _global = new Dictionary<string, string>(StringComparer.Ordinal);
        if (contentRoot is not null)
        {
            _global["build_property.DotNetGEContentRoot"] = contentRoot;
        }

        if (rootNamespace is not null)
        {
            _global["build_property.RootNamespace"] = rootNamespace;
        }
    }

    public override AnalyzerConfigOptions GlobalOptions => new Table(_global);

    public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => new Table(new Dictionary<string, string>());

    public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => new Table(new Dictionary<string, string>());

    private sealed class Table : AnalyzerConfigOptions
    {
        private readonly Dictionary<string, string> _values;

        public Table(Dictionary<string, string> values)
        {
            _values = values;
        }

        public override bool TryGetValue(string key, out string value) => _values.TryGetValue(key, out value!);
    }
}

/// <summary>The result of running the catalog generator over some content and a piece of game code.</summary>
internal sealed class CatalogRun
{
    public CatalogRun(ImmutableArray<Diagnostic> generatorDiagnostics, ImmutableArray<Diagnostic> compilationErrors, Dictionary<string, string> sources, Compilation compilation)
    {
        GeneratorDiagnostics = generatorDiagnostics;
        CompilationErrors = compilationErrors;
        Sources = sources;
        Compilation = compilation;
    }

    public ImmutableArray<Diagnostic> GeneratorDiagnostics { get; }

    public ImmutableArray<Diagnostic> CompilationErrors { get; }

    public Dictionary<string, string> Sources { get; }

    public Compilation Compilation { get; }

    public string Catalog => Sources["DotNetGE.AssetCatalog.g.cs"];

    /// <summary>Loads the compiled game assembly so a test can read what the generated catalog holds.</summary>
    public Assembly Load()
    {
        using var stream = new MemoryStream();
        var emit = Compilation.Emit(stream);
        Assert.IsTrue(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        return Assembly.Load(stream.ToArray());
    }
}

internal static class CatalogHarness
{
    /// <summary>Two runtime types a game would load Assets as; game code of every test compiles beside them.</summary>
    public const string GameTypes = """
        namespace Game
        {
            public sealed class Texture { }
            public sealed class Sound { }
        }
        """;

    public const string ContentRoot = "C:/proj/content";

    public static string Path(string relative) => ContentRoot + "/" + relative;

    public static CatalogRun Run(IEnumerable<ContentFile> files, string gameCode = "", string? contentRoot = ContentRoot, string? rootNamespace = "Sample")
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(System.IO.Path.PathSeparator)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToList();
        var compilation = CSharpCompilation.Create(
            "Sample",
            [CSharpSyntaxTree.ParseText(GameTypes), CSharpSyntaxTree.ParseText(gameCode)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, generalDiagnosticOption: ReportDiagnostic.Error));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new AssetCatalogGenerator().AsSourceGenerator()],
            files,
            parseOptions: null,
            optionsProvider: new FixedOptions(contentRoot, rootNamespace));
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);

        var sources = driver.GetRunResult().Results
            .SelectMany(r => r.GeneratedSources)
            .ToDictionary(s => s.HintName, s => s.SourceText.ToString().Replace("\r\n", "\n", StringComparison.Ordinal));
        var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error && d.Id != "CS8019").ToImmutableArray();
        return new CatalogRun(diagnostics, errors, sources, output);
    }

    public static void AssertGolden(string goldenFile, string actual)
    {
        var path = System.IO.Path.Combine(AppContext.BaseDirectory, "Golden", goldenFile);
        var sourcePath = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Golden", goldenFile));
        if (Environment.GetEnvironmentVariable("DOTNETGE_UPDATE_GOLDEN") == "1")
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(sourcePath)!);
            File.WriteAllText(sourcePath, actual);
            return;
        }

        var expected = File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.AreEqual(expected, actual, $"Generated source differs from {goldenFile}. If the change is intended, rerun with DOTNETGE_UPDATE_GOLDEN=1 and review the diff.");
    }
}

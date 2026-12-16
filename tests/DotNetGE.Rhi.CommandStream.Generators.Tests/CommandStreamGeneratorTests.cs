using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using DotNetGE.Rhi.CommandStream.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Tests.Rhi.CommandStream.Generators;

/// <summary>
/// Golden generated-source tests of the Command Stream schema generator (ADR 0021, ADR 0020): a small schema covering every field type
/// is generated and compared with the checked-in golden files, and the real schema's generated JS decoder must equal the file the
/// browser Backend ships. Rerun with DOTNETGE_UPDATE_GOLDEN=1 to rewrite the goldens (and the shipped JS) after an intended change.
/// </summary>
[TestClass]
public sealed class CommandStreamGeneratorTests
{
    private const string SmallSchema =
        "# A small schema that touches every field type.\n" +
        "1 Make thing:handle size:u64 usage:u32 weight:f32 label:utf8\n" +
        "2 Stop thing:handle\n" +
        "3 Fill thing:handle data:bytes ids:handle[] words:u32[] wide:u64[] floats:f32[]\n" +
        "4 Tick\n";

    private sealed class InMemoryText(string path, string text) : AdditionalText
    {
        public override string Path { get; } = path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text, Encoding.UTF8);
    }

    private sealed record Output(ImmutableArray<Diagnostic> Diagnostics, Dictionary<string, string> Sources);

    private static Output Generate(string schema, string fileName = "command-stream.schema")
    {
        var compilation = CSharpCompilation.Create("Sample", [], [], new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver driver = CSharpGeneratorDriver.Create([new CommandStreamGenerator().AsSourceGenerator()], [new InMemoryText(fileName, schema)]);
        driver = driver.RunGenerators(compilation);
        var result = driver.GetRunResult();
        var sources = result.Results.SelectMany(r => r.GeneratedSources).ToDictionary(s => s.HintName, s => s.SourceText.ToString().Replace("\r\n", "\n", StringComparison.Ordinal));
        return new Output(result.Diagnostics, sources);
    }

    // The JS module rides in the generated C# as a raw string constant; the text between the delimiters (minus the newline after the opening one) is the file.
    private static string JsOf(Output output) => output.Sources["CommandStreamJs.g.cs"].Split("\"\"\"")[1][1..];

    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "DotNetGE.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Could not find the repository root above " + AppContext.BaseDirectory);
    }

    private static bool UpdateGolden => Environment.GetEnvironmentVariable("DOTNETGE_UPDATE_GOLDEN") == "1";

    private static void AssertFile(string path, string actual, string what)
    {
        if (UpdateGolden)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, actual);
            return;
        }

        var expected = File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.AreEqual(expected, actual, $"{what} differs from {path}. If the change is intended, rerun with DOTNETGE_UPDATE_GOLDEN=1 and review the diff.");
    }

    private static void AssertGolden(string goldenFile, string actual) =>
        AssertFile(Path.Combine(RepoRoot(), "tests", "DotNetGE.Rhi.CommandStream.Generators.Tests", "Golden", goldenFile), actual, "Generated source");

    [TestMethod]
    public void The_layout_table_is_generated_from_the_schema()
    {
        var output = Generate(SmallSchema);
        Assert.AreEqual(0, output.Diagnostics.Length, string.Join("\n", output.Diagnostics));
        AssertGolden("CommandSchema.g.cs.txt", output.Sources["CommandSchema.g.cs"]);
    }

    [TestMethod]
    public void A_typed_encoder_is_generated_for_every_record()
    {
        AssertGolden("CommandStreamEncoding.g.cs.txt", Generate(SmallSchema).Sources["CommandStreamEncoding.g.cs"]);
    }

    [TestMethod]
    public void The_js_decoder_is_generated_from_the_same_schema()
    {
        AssertGolden("command-stream.g.mjs.txt", JsOf(Generate(SmallSchema)));
    }

    [TestMethod]
    public void The_js_the_browser_backend_ships_is_what_the_real_schema_generates()
    {
        var root = RepoRoot();
        var schema = File.ReadAllText(Path.Combine(root, "src", "Rhi.CommandStream", "command-stream.schema"));
        AssertFile(Path.Combine(root, "src", "Rhi.WebGpu", "js", "command-stream.g.mjs"), JsOf(Generate(schema)), "The shipped JS decoder");
    }

    [TestMethod]
    public void Generation_ignores_other_additional_files()
    {
        var output = Generate(SmallSchema, "something-else.txt");
        Assert.AreEqual(0, output.Sources.Count);
    }

    [TestMethod]
    [DataRow("1 Make thing:nope", "DNGECS001")]
    [DataRow("x Make thing:u32", "DNGECS002")]
    [DataRow("1 Make a:u32\n1 Again b:u32", "DNGECS003")]
    [DataRow("1 Make a:u32 a:u32", "DNGECS004")]
    [DataRow("1 Make a", "DNGECS001")]
    [DataRow("1", "DNGECS002")]
    public void A_malformed_schema_is_reported_and_generates_nothing(string schema, string id)
    {
        var output = Generate(schema + "\n");
        Assert.IsTrue(output.Diagnostics.Any(d => d.Id == id && d.Severity == DiagnosticSeverity.Error), $"Expected {id}, got: " + string.Join(" | ", output.Diagnostics));
        Assert.AreEqual(0, output.Sources.Count);
    }
}

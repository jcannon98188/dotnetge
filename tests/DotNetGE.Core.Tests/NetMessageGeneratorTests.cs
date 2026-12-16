using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using DotNetGE.Core.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Tests.Core;

/// <summary>Tests of the network message generator (ADR 0005, ADR 0020): what it emits for a [NetMessage] struct and the rules it enforces.</summary>
[TestClass]
public sealed class NetMessageGeneratorTests
{
    // The few types of DotNetGE.Net the generator keys on, so this project needs no reference to the Net package: the shapes are the real ones'.
    private const string NetStubs = """
        using System;
        using DotNetGE.Ecs;

        namespace DotNetGE.Net
        {
            [AttributeUsage(AttributeTargets.Struct)]
            public sealed class NetMessageAttribute : Attribute { }

            public interface INetMessage
            {
                static abstract NetMessageDescriptor Descriptor { get; }
            }

            public sealed class NetMessageDescriptor
            {
                public NetMessageDescriptor(ulong stableId, string name, int size, ComponentField[] fields) { }
            }
        }
        """;

    private static (ImmutableArray<Diagnostic> GeneratorDiagnostics, ImmutableArray<Diagnostic> CompilationErrors, Dictionary<string, string> Sources) Generate(string source, bool withNet = true)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToList();
        var trees = withNet ? new[] { CSharpSyntaxTree.ParseText(NetStubs), CSharpSyntaxTree.ParseText(source) } : [CSharpSyntaxTree.ParseText(source)];
        var compilation = CSharpCompilation.Create(
            "Sample",
            trees,
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, generalDiagnosticOption: ReportDiagnostic.Error, allowUnsafe: true));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new NetMessageGenerator().AsSourceGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        var sources = driver.GetRunResult().Results.SelectMany(r => r.GeneratedSources).ToDictionary(s => s.HintName, s => s.SourceText.ToString().Replace("\r\n", "\n", StringComparison.Ordinal));
        var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error && d.Id != "CS8019").ToImmutableArray();
        return (diagnostics, errors, sources);
    }

    [TestMethod]
    public void Each_message_gets_a_descriptor_of_the_fields_that_travel()
    {
        var (diagnostics, errors, sources) = Generate("""
            using DotNetGE.Ecs;
            using DotNetGE.Net;

            namespace Sample
            {
                public struct Pair { public short A; public short B; }

                [NetMessage]
                public partial struct Move
                {
                    public int Sequence;
                    public Entity Who;
                    public Pair Where;
                    public bool Fast;
                }
            }
            """);

        Assert.AreEqual(0, diagnostics.Length, string.Join("\n", diagnostics));
        Assert.AreEqual(0, errors.Length, string.Join("\n", errors));
        CollectionAssert.AreEquivalent(new[] { "GeneratedNetMessages.g.cs", "Sample.Move.NetMessage.g.cs" }, sources.Keys.ToArray());
        var move = sources["Sample.Move.NetMessage.g.cs"];
        StringAssert.Contains(move, "partial struct Move : global::DotNetGE.Net.INetMessage");
        StringAssert.Contains(move, "ComponentFieldKind.Int32");
        StringAssert.Contains(move, "ComponentFieldKind.Entity");
        StringAssert.Contains(move, "ComponentFieldKind.Int16");
        StringAssert.Contains(move, "ComponentFieldKind.Bool");
        StringAssert.Contains(move, "\"Where.A\"");
        StringAssert.Contains(sources["GeneratedNetMessages.g.cs"], "global::Sample.Move.Descriptor");
        StringAssert.Contains(sources["GeneratedNetMessages.g.cs"], "namespace Sample");
    }

    [TestMethod]
    public void A_message_nested_in_partial_types_is_generated_inside_them()
    {
        var (diagnostics, errors, sources) = Generate("""
            using DotNetGE.Net;

            namespace Sample
            {
                public static partial class Outer
                {
                    [NetMessage]
                    public partial struct Inner { public long Value; }
                }
            }
            """);

        Assert.AreEqual(0, diagnostics.Length, string.Join("\n", diagnostics));
        Assert.AreEqual(0, errors.Length, string.Join("\n", errors));
        StringAssert.Contains(sources["Sample.Outer.Inner.NetMessage.g.cs"], "partial class Outer");
    }

    [TestMethod]
    public void The_stable_id_comes_from_the_name_so_it_is_the_same_on_every_machine()
    {
        var (_, _, first) = Generate("using DotNetGE.Net; namespace Sample { [NetMessage] public partial struct A { public int X; } }");
        var (_, _, second) = Generate("using DotNetGE.Net; namespace Sample { [NetMessage] public partial struct A { public int X; public int Y; } }");

        var line = first["Sample.A.NetMessage.g.cs"].Split('\n').Single(l => l.Contains("UL,", StringComparison.Ordinal));
        Assert.IsTrue(second["Sample.A.NetMessage.g.cs"].Contains(line, StringComparison.Ordinal), "the id does not depend on the fields");
    }

    [TestMethod]
    public void An_assembly_without_the_Net_package_generates_nothing_for_the_registry()
    {
        var (_, _, sources) = Generate("namespace Sample { public sealed class Nothing { } }", withNet: false);

        Assert.AreEqual(0, sources.Count);
    }

    [TestMethod]
    [DataRow("public struct S { public int X; }", "DNGENM001")]
    [DataRow("public partial struct S { public string Name; }", "DNGENM002")]
    [DataRow("public partial struct S<T> where T : unmanaged { public T Value; }", "DNGENM003")]
    [DataRow("private partial struct S { public int X; }", "DNGENM004")]
    [DataRow("public partial struct S { public TextHandle Title; }", "DNGENM006")]
    [DataRow("public partial struct S { }", "DNGENM007")]
    public void A_struct_that_cannot_be_a_message_is_an_error_naming_the_rule(string declaration, string id)
    {
        var (diagnostics, _, _) = Generate($"using DotNetGE.Ecs; using DotNetGE.Net; namespace Sample {{ public static partial class Host {{ [NetMessage] {declaration} }} }}");

        var diagnostic = diagnostics.Single();
        Assert.AreEqual(id, diagnostic.Id);
        Assert.AreEqual(DiagnosticSeverity.Error, diagnostic.Severity);
    }
}

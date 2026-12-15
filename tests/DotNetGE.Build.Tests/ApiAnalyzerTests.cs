using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using DotNetGE.Api.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Build.Tests;

using Diagnostic = Microsoft.CodeAnalysis.Diagnostic;

/// <summary>The public-API analyzer and its Stable and Unstable tiers (ADR 0030).</summary>
[TestClass]
public sealed class ApiAnalyzerTests
{
    private const string UnstableAttribute = """
        namespace DotNetGE
        {
            [System.AttributeUsage(System.AttributeTargets.All)]
            internal sealed class UnstableApiAttribute : System.Attribute { }
        }
        """;

    private sealed class Text(string path, string text) : AdditionalText
    {
        public override string Path { get; } = path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    private static CSharpCompilation Compile(string source)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(System.IO.Path.PathSeparator)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create(
            "Sample",
            [CSharpSyntaxTree.ParseText(UnstableAttribute), CSharpSyntaxTree.ParseText(source)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
    }

    private static Diagnostic[] Analyze(string source, string shipped = "", string unshipped = "")
    {
        var files = ImmutableArray.Create<AdditionalText>(new Text("PublicAPI.Shipped.txt", shipped), new Text("PublicAPI.Unshipped.txt", unshipped));
        var driver = Compile(source).WithAnalyzers([new ApiSurfaceAnalyzer()], new AnalyzerOptions(files));
        return driver.GetAnalyzerDiagnosticsAsync().Result.Where(d => d.Id.StartsWith("DNGE03", StringComparison.Ordinal)).OrderBy(d => d.Id).ThenBy(d => d.GetMessage()).ToArray();
    }

    private static string[] Surface(string source) => ApiSurface.Lines(Compile(source)).ToArray();

    [TestMethod]
    public void The_surface_lists_public_types_and_members_in_a_reviewable_one_line_form()
    {
        var lines = Surface("""
            namespace N
            {
                public enum E { A, B = 5 }
                public class Foo
                {
                    public int Bar(string s, ref int r) => 0;
                    public int P { get; set; }
                    public int Q { get; private set; }
                    public const int C = 3;
                    public event System.EventHandler? Changed;
                    public static Foo operator +(Foo a, Foo b) => a;
                    protected void Hook() { }
                    internal void Hidden() { }
                    private void Secret() { }
                    public class Nested { }
                }
                public sealed class Sealed { protected void Never() { } }
                internal class Internal { public void X() { } }
                public interface I<T> { T Get(); }
            }
            """);

        CollectionAssert.AreEquivalent(
            new[]
            {
                "N.E",
                "N.E.A = 0 -> N.E",
                "N.E.B = 5 -> N.E",
                "N.Foo",
                "N.Foo.Foo() -> void",
                "N.Foo.Bar(string, ref int) -> int",
                "N.Foo.P.get -> int",
                "N.Foo.P.set -> void",
                "N.Foo.Q.get -> int",
                "N.Foo.C = 3 -> int",
                "N.Foo.Changed -> System.EventHandler?",
                "N.Foo.operator +(N.Foo, N.Foo) -> N.Foo",
                "N.Foo.Hook() -> void",
                "N.Foo.Nested",
                "N.Foo.Nested.Nested() -> void",
                "N.Sealed",
                "N.Sealed.Sealed() -> void",
                "N.I<T>",
                "N.I<T>.Get() -> T",
            },
            lines,
            string.Join(" | ", lines.Order()));
    }

    [TestMethod]
    public void A_public_type_missing_from_the_api_files_is_reported_with_the_line_to_add()
    {
        var d = Analyze("namespace N { public class Foo { } }").Where(x => x.Id == "DNGE0301").Select(x => x.GetMessage()).ToArray();

        Assert.HasCount(2, d);
        Assert.IsTrue(d.Any(m => m.Contains("'N.Foo'")), string.Join("|", d));
        Assert.IsTrue(d.Any(m => m.Contains("'N.Foo.Foo() -> void'")), string.Join("|", d));
    }

    [TestMethod]
    public void A_surface_that_matches_the_shipped_and_unshipped_files_is_clean()
    {
        var d = Analyze("namespace N { public class Foo { public void M() { } } }", shipped: "N.Foo\nN.Foo.Foo() -> void\n", unshipped: "N.Foo.M() -> void\n");

        Assert.IsEmpty(d.Select(x => x.GetMessage()).ToArray());
    }

    [TestMethod]
    public void A_line_for_an_api_that_no_longer_exists_is_reported_as_stale()
    {
        var d = Analyze("namespace N { public class Foo { } }", shipped: "N.Foo\nN.Foo.Foo() -> void\nN.Foo.Gone() -> void\n");

        var stale = d.Single();
        Assert.AreEqual("DNGE0302", stale.Id);
        StringAssert.Contains(stale.GetMessage(), "N.Foo.Gone() -> void");
        StringAssert.Contains(stale.GetMessage(), "*REMOVED*");
    }

    [TestMethod]
    public void A_removed_marker_retires_a_shipped_line()
    {
        var d = Analyze("namespace N { public class Foo { } }", shipped: "N.Foo\nN.Foo.Foo() -> void\nN.Foo.Gone() -> void\n", unshipped: "*REMOVED*N.Foo.Gone() -> void\n");

        Assert.IsEmpty(d.Select(x => x.GetMessage()).ToArray());
    }

    [TestMethod]
    public void Internal_and_private_members_need_no_lines()
    {
        var d = Analyze("namespace N { internal class Foo { public void M() { } } }");

        Assert.IsEmpty(d.Select(x => x.GetMessage()).ToArray());
    }

    [TestMethod]
    public void An_unstable_marked_type_lists_its_members_with_the_unstable_tag()
    {
        var lines = Surface("namespace N { [DotNetGE.UnstableApi] public class Spi { public void M() { } } }");

        CollectionAssert.AreEquivalent(new[] { "[unstable] N.Spi", "[unstable] N.Spi.Spi() -> void", "[unstable] N.Spi.M() -> void" }, lines);
    }

    [TestMethod]
    public void An_unstable_marked_member_of_a_stable_type_is_tagged_alone_and_may_expose_unstable_types()
    {
        const string source = """
            namespace N
            {
                [DotNetGE.UnstableApi] public class Spi { }
                public class Game { public int Fine() => 0; [DotNetGE.UnstableApi] public void Take(Spi s) { } }
            }
            """;

        var lines = Surface(source);

        Assert.IsTrue(lines.Contains("[unstable] N.Game.Take(N.Spi) -> void"), string.Join("|", lines));
        Assert.IsTrue(lines.Contains("N.Game.Fine() -> int"), string.Join("|", lines));
        Assert.IsFalse(Analyze(source, unshipped: string.Join("\n", lines)).Any(x => x.Id == "DNGE0303"), "an unstable member may expose an unstable type");
    }

    [TestMethod]
    public void An_assembly_marked_unstable_makes_every_public_api_unstable()
    {
        var lines = Surface("[assembly: DotNetGE.UnstableApi] namespace N { public class A { } }");

        Assert.IsTrue(lines.All(l => l.StartsWith("[unstable] ", StringComparison.Ordinal)), string.Join("|", lines));
    }

    [TestMethod]
    public void A_stable_line_for_an_unstable_api_is_a_tier_mismatch()
    {
        var d = Analyze(
            "namespace N { [DotNetGE.UnstableApi] public class Spi { } }",
            shipped: "N.Spi\nN.Spi.Spi() -> void\n");

        CollectionAssert.AreEquivalent(new[] { "DNGE0301", "DNGE0301", "DNGE0302", "DNGE0302" }, d.Select(x => x.Id).ToArray());
    }

    [TestMethod]
    public void A_stable_api_that_exposes_an_unstable_type_is_a_tier_leak()
    {
        var d = Analyze(
            """
            namespace N
            {
                [DotNetGE.UnstableApi] public class Spi { }
                public class Game { public Spi Get() => new Spi(); public void Take(Spi s) { } public int Fine() => 0; }
            }
            """,
            shipped: "[unstable] N.Spi\n[unstable] N.Spi.Spi() -> void\nN.Game\nN.Game.Game() -> void\nN.Game.Get() -> N.Spi\nN.Game.Take(N.Spi) -> void\nN.Game.Fine() -> int\n");

        var leaks = d.Where(x => x.Id == "DNGE0303").Select(x => x.GetMessage()).ToArray();
        Assert.HasCount(2, leaks);
        Assert.IsTrue(leaks.All(m => m.Contains("N.Spi")), string.Join("|", leaks));
        Assert.IsTrue(d.All(x => x.Id == "DNGE0303"), string.Join("|", d.Select(x => x.Id)));
    }

    [TestMethod]
    public void An_unstable_api_may_expose_other_unstable_types()
    {
        var d = Analyze(
            "namespace N { [DotNetGE.UnstableApi] public class A { public B Get() => new B(); } [DotNetGE.UnstableApi] public class B { } }",
            shipped: "[unstable] N.A\n[unstable] N.A.A() -> void\n[unstable] N.A.Get() -> N.B\n[unstable] N.B\n[unstable] N.B.B() -> void\n");

        Assert.IsEmpty(d.Select(x => x.GetMessage()).ToArray());
    }
}

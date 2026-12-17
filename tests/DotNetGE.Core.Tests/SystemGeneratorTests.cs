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

/// <summary>
/// Golden generated-source tests and build-time diagnostics of the System generator (ADR 0020: source generators are tested by golden
/// generated-source tests). The Component generator runs beside it so the generated System code is compiled against real descriptors.
/// </summary>
[TestClass]
public sealed class SystemGeneratorTests
{
    private const string Prelude = """
        using DotNetGE.Ecs;
        using DotNetGE.Hosting;
        using DotNetGE.Systems;

        namespace Sample
        {
            [Component] public partial struct Position { public float X; public float Y; }
            [Component] public partial struct Velocity { public float Dx; public float Dy; }
            [Component] public partial struct Health { public int Value; }
            [Component] public partial struct Frozen { }
            [Resource] public partial struct Score { public int Points; }
            [Event] public partial struct Hit { public int Amount; }
            [Service] public sealed class Ledger { }
            public sealed class NotAService { }
            public struct NotAComponent { public int Value; }
        """;

    private const string StoreSample = """
        using DotNetGE.Ecs;
        using DotNetGE.Hosting;
        using DotNetGE.Systems;

        namespace Sample
        {
            [Component] public partial struct Position { public float X; public float Y; }
            [Resource] public partial struct Score { public int Points; }
            [Event] public partial struct Hit { public int Amount; }
            [Service] public sealed class Ledger { public int Total; }
            [Service] public interface IClock { long Now { get; } }

            public static class Rules
            {
                [System(Phase.Update)]
                public static void Announce(EventWriter<Hit> hits, in IClock clock)
                {
                    hits.Send(new Hit { Amount = (int)clock.Now });
                }

                [System(Phase.Update)]
                [After("Sample.Rules.Announce")]
                public static void Tally(EventReader<Hit> hits, ref Score score, ref Ledger ledger)
                {
                    foreach (var hit in hits)
                    {
                        score.Points += hit.Amount;
                        ledger.Total += hit.Amount;
                    }
                }

                [System(Phase.Update)]
                public static void Drift(ref Position position, in Score score, in IClock? clock)
                {
                    position.X += score.Points;
                }
            }
        }
        """;

    private const string Sample = """
        using DotNetGE.Ecs;
        using DotNetGE.Systems;

        namespace Sample
        {
            [Component] public partial struct Position { public float X; public float Y; }
            [Component] public partial struct Velocity { public float Dx; public float Dy; }
            [Component] public partial struct Health { public int Value; }
            [Component] public partial struct Frozen { }

            public static class Movement
            {
                [System(Phase.Update)]
                [InSet("Motion")]
                [Without<Frozen>]
                public static void Move(ref Position position, in Velocity velocity)
                {
                    position.X += velocity.Dx;
                    position.Y += velocity.Dy;
                }
            }

            internal static class Damage
            {
                [System(Phase.Update)]
                [After("Motion")]
                [Before("Render.Draw")]
                [With<Frozen>]
                internal static void Cull(in Health health, Entity entity, CommandBuffer commands)
                {
                    if (health.Value <= 0)
                    {
                        commands.Destroy(entity);
                    }
                }
            }

            public static class Render
            {
                [System(Phase.Update)]
                public static void Draw(in Position position, in Health health)
                {
                }
            }

            public static class Tracking
            {
                [System(Phase.Update)]
                [Changed<Position>]
                public static void Mirror(in Position position, ref Health health)
                {
                    health.Value = (int)position.X;
                }
            }

            public static class Lifecycle
            {
                [System(Phase.Startup)]
                public static void Spawn(CommandBuffer commands)
                {
                    commands.Create();
                }

                [System(Phase.Shutdown)]
                public static void Compact(World world)
                {
                }
            }
        }
        """;

    private static (ImmutableArray<Diagnostic> GeneratorDiagnostics, ImmutableArray<Diagnostic> CompilationErrors, Dictionary<string, string> Sources) Generate(string source)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToList();
        var compilation = CSharpCompilation.Create(
            "Sample",
            [CSharpSyntaxTree.ParseText(source)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, generalDiagnosticOption: ReportDiagnostic.Error));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new ComponentGenerator().AsSourceGenerator(), new SystemGenerator().AsSourceGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);

        var sources = driver.GetRunResult().Results.SelectMany(r => r.GeneratedSources).ToDictionary(s => s.HintName, s => s.SourceText.ToString().Replace("\r\n", "\n", StringComparison.Ordinal));
        var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error && d.Id != "CS8019").ToImmutableArray();
        return (diagnostics, errors, sources);
    }

    private static void AssertGolden(string goldenFile, string actual)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Golden", goldenFile);
        var sourcePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Golden", goldenFile));
        if (Environment.GetEnvironmentVariable("DOTNETGE_UPDATE_GOLDEN") == "1")
        {
            File.WriteAllText(sourcePath, actual);
            return;
        }

        var expected = File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.AreEqual(expected, actual, $"Generated source differs from {goldenFile}. If the change is intended, rerun with DOTNETGE_UPDATE_GOLDEN=1 and review the diff.");
    }

    private static ImmutableArray<Diagnostic> DiagnosticsOf(string members) => Generate(Prelude + "\n" + members + "\n}\n").GeneratorDiagnostics;

    [TestMethod]
    public void Systems_become_descriptors_in_one_registry_sorted_by_name()
    {
        var (diagnostics, errors, sources) = Generate(Sample);

        Assert.AreEqual(0, diagnostics.Length, string.Join("\n", diagnostics));
        Assert.AreEqual(0, errors.Length, string.Join("\n", errors));
        AssertGolden("Systems.g.cs.txt", sources["GeneratedSystems.g.cs"]);
    }

    [TestMethod]
    public void Systems_that_take_Services_Resources_and_Events_declare_that_access_and_fetch_them_through_the_World()
    {
        var (diagnostics, errors, sources) = Generate(StoreSample);

        Assert.AreEqual(0, diagnostics.Length, string.Join("\n", diagnostics));
        Assert.AreEqual(0, errors.Length, string.Join("\n", errors));
        AssertGolden("StoreSystems.g.cs.txt", sources["GeneratedSystems.g.cs"]);
    }

    private const string ActionSample = """
        using DotNetGE.Ecs;
        using DotNetGE.Input;
        using DotNetGE.Systems;

        namespace Sample
        {
            [Component] public partial struct Position { public float X; public float Y; }

            public static class Control
            {
                [System(Phase.Input)]
                public static void Feed(ref ActionStates actions) { }

                [System(Phase.FixedUpdate)]
                public static void Move(ref Position position, in ActionStates actions) { }

                [System(Phase.Update)]
                public static void Look(in ActionStates? actions) { }
            }
        }
        """;

    [TestMethod]
    public void A_System_takes_the_Action_State_as_a_Resource_read_with_in_and_written_with_ref()
    {
        var (diagnostics, errors, sources) = Generate(ActionSample);

        Assert.AreEqual(0, diagnostics.Length, string.Join("\n", diagnostics));
        Assert.AreEqual(0, errors.Length, string.Join("\n", errors));
        AssertGolden("ActionStateSystems.g.cs.txt", sources["GeneratedSystems.g.cs"]);
    }

    [TestMethod]
    public void Generated_store_System_source_is_identical_across_runs()
    {
        Assert.AreEqual(Generate(StoreSample).Sources["GeneratedSystems.g.cs"], Generate(StoreSample).Sources["GeneratedSystems.g.cs"]);
    }

    [TestMethod]
    [DataRow("public static class C { [System(Phase.Update)] public static void M(Ledger ledger) { } }", "DNGECO011", DisplayName = "Service without in or ref")]
    [DataRow("public static class C { [System(Phase.Update)] public static void M(Score score) { } }", "DNGECO011", DisplayName = "Resource by value")]
    [DataRow("public static class C { [System(Phase.Update)] public static void M(ref EventWriter<Hit> hits) { } }", "DNGECO011", DisplayName = "Event writer by reference")]
    [DataRow("public static class C { [System(Phase.Update)] public static void M(in NotAService service) { } }", "DNGECO020", DisplayName = "unknown Service: a class that is not a [Service]")]
    [DataRow("public static class C { [System(Phase.Update)] public static void M(ref NotAService service) { } }", "DNGECO020", DisplayName = "unknown Service taken exclusively")]
    [DataRow("public static class C { [System(Phase.Update)] public static void M(ref Ledger a, in Ledger b) { } }", "DNGECO021", DisplayName = "Service taken exclusively and shared in one System")]
    [DataRow("public static class C { [System(Phase.Update)] public static void M(in Ledger a, in Ledger b) { } }", "DNGECO021", DisplayName = "Service taken twice")]
    [DataRow("public static class C { [System(Phase.Update)] public static void M(ref Score a, in Score b) { } }", "DNGECO021", DisplayName = "Resource read and written in one System")]
    [DataRow("public static class C { [System(Phase.Update)] public static void M(EventWriter<Hit> a, EventReader<Hit> b) { } }", "DNGECO021", DisplayName = "Event sent and read in one System")]
    [DataRow("public static class C { [System(Phase.Update)] public static void M(EventReader<Hit> a, EventReader<Hit> b) { } }", "DNGECO021", DisplayName = "Event reader taken twice")]
    public void A_System_that_misuses_a_Service_Resource_or_Event_is_an_error_naming_the_rule(string members, string id)
    {
        var diagnostic = DiagnosticsOf(members).Single();

        Assert.AreEqual(id, diagnostic.Id);
        Assert.AreEqual(DiagnosticSeverity.Error, diagnostic.Severity);
    }

    [TestMethod]
    [DataRow("public static class C { [System(Phase.Update)] public static void M(in Ledger? ledger) { } }", DisplayName = "optional Service")]
    [DataRow("public static class C { [System(Phase.Update)] public static void M(ref Score score, in Ledger ledger, EventWriter<Hit> hits) { } }", DisplayName = "all three")]
    [DataRow("public static class C { [System(Phase.Update)] public static void M(ref Position position, in Score score) { } }", DisplayName = "Component with a Resource")]
    [DataRow("public static class C { [System(Phase.Update)] public static void M(World world, in Ledger ledger) { } }", DisplayName = "Exclusive System that also takes a Service")]
    public void A_System_may_take_Services_Resources_and_Events_beside_its_Components(string members)
    {
        var diagnostics = DiagnosticsOf(members);

        Assert.AreEqual(0, diagnostics.Length, string.Join("\n", diagnostics));
    }

    [TestMethod]
    public void Generated_System_source_is_identical_across_runs()
    {
        Assert.AreEqual(Generate(Sample).Sources["GeneratedSystems.g.cs"], Generate(Sample).Sources["GeneratedSystems.g.cs"]);
    }

    [TestMethod]
    public void An_assembly_without_Systems_generates_an_empty_registry()
    {
        var (diagnostics, errors, sources) = Generate("namespace Sample { public sealed class Nothing { } }");

        Assert.AreEqual(0, diagnostics.Length);
        Assert.AreEqual(0, errors.Length);
        Assert.IsFalse(sources["GeneratedSystems.g.cs"].Contains("SystemDescriptor(", StringComparison.Ordinal));
    }

    [TestMethod]
    [DataRow("public class C { [System(Phase.Update)] public void M(ref Position p) { } }", "DNGECO010", DisplayName = "not static")]
    [DataRow("public static class C { [System(Phase.Update)] public static int M(ref Position p) => 0; }", "DNGECO010", DisplayName = "returns a value")]
    [DataRow("public static class C { [System(Phase.Update)] public static void M<T>(ref Position p) { } }", "DNGECO010", DisplayName = "generic method")]
    [DataRow("public static class C { [System(Phase.Update)] private static void M(ref Position p) { } }", "DNGECO010", DisplayName = "private method")]
    [DataRow("public static class C { [System(Phase.Update)] public static void M(Position p) { } }", "DNGECO011", DisplayName = "Component by value")]
    [DataRow("public static class C { [System(Phase.Update)] public static void M(ref NotAComponent p) { } }", "DNGECO011", DisplayName = "not a Component")]
    [DataRow("public static class C { [System(Phase.Update)] public static void M(int count) { } }", "DNGECO011", DisplayName = "unsupported parameter")]
    [DataRow("public static class C { [System(Phase.Update)] public static void M(ref Position a, in Position b) { } }", "DNGECO012", DisplayName = "Component declared twice")]
    [DataRow("public static class C { [System(Phase.Update)] [With<Frozen>] [Without<Frozen>] public static void M(ref Position a) { } }", "DNGECO013", DisplayName = "With and Without the same Component")]
    [DataRow("public static class C { [System(Phase.Update)] [Without<Position>] public static void M(ref Position a) { } }", "DNGECO013", DisplayName = "Without a Component it accesses")]
    [DataRow("public static class C { [System(Phase.Update)] public static void M(World world, ref Position a) { } }", "DNGECO014", DisplayName = "Exclusive System with a Query")]
    [DataRow("public static class C { [System(Phase.Update)] [With<Frozen>] public static void M(World world) { } }", "DNGECO014", DisplayName = "Exclusive System with a filter")]
    [DataRow("public static class C { [System(Phase.Update)] public static void M(ref Frozen tag) { } }", "DNGECO015", DisplayName = "data access to a Tag")]
    public void A_System_that_breaks_a_rule_is_an_error_naming_the_rule(string members, string id)
    {
        var diagnostic = DiagnosticsOf(members).Single();

        Assert.AreEqual(id, diagnostic.Id);
        Assert.AreEqual(DiagnosticSeverity.Error, diagnostic.Severity);
    }

    [TestMethod]
    public void An_ordering_constraint_that_names_nothing_is_a_warning_because_the_target_may_live_in_another_assembly()
    {
        var diagnostic = DiagnosticsOf("public static class C { [System(Phase.Update)] [After(\"Elsewhere.Other\")] public static void M(ref Position a) { } }").Single();

        Assert.AreEqual("DNGECO016", diagnostic.Id);
        Assert.AreEqual(DiagnosticSeverity.Warning, diagnostic.DefaultSeverity);
    }

    [TestMethod]
    public void Ordering_constraints_that_form_a_cycle_are_an_error()
    {
        var diagnostics = DiagnosticsOf("""
            public static class C
            {
                [System(Phase.Update)] [After("C.B")] public static void A(ref Position a) { }
                [System(Phase.Update)] [After("C.A")] public static void B(ref Velocity b) { }
            }
            """);

        Assert.AreEqual("DNGECO017", diagnostics.Single().Id);
        Assert.AreEqual(DiagnosticSeverity.Error, diagnostics.Single().Severity);
    }

    [TestMethod]
    public void A_constraint_that_reaches_only_other_Phases_is_an_error()
    {
        var diagnostics = DiagnosticsOf("""
            public static class C
            {
                [System(Phase.Update)] [After("C.B")] public static void A(ref Position a) { }
                [System(Phase.FixedUpdate)] public static void B(ref Velocity b) { }
            }
            """);

        Assert.AreEqual("DNGECO018", diagnostics.Single().Id);
    }

    [TestMethod]
    public void Two_Systems_with_one_full_name_are_an_error()
    {
        var diagnostics = DiagnosticsOf("""
            public static class C
            {
                [System(Phase.Update)] public static void A(ref Position a) { }
                [System(Phase.Update)] public static void A(ref Velocity b) { }
            }
            """);

        Assert.AreEqual("DNGECO019", diagnostics.Single().Id);
    }

    [TestMethod]
    public void A_System_Set_name_satisfies_a_constraint()
    {
        var diagnostics = DiagnosticsOf("""
            public static class C
            {
                [System(Phase.Update)] [InSet("Physics")] public static void A(ref Position a) { }
                [System(Phase.Update)] [After("Physics")] public static void B(ref Velocity b) { }
            }
            """);

        Assert.AreEqual(0, diagnostics.Length, string.Join("\n", diagnostics));
    }
}

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using DotNetGE.Core.Generators;
using DotNetGE.Localisation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Tests.Content;

/// <summary>
/// The String Table catalogue generator (ADR 0024, AC1 of ticket 34): typed <c>StringKey</c> members from the default locale's String Tables, so a key that is
/// not in the String Table is a compile error. Source generators are tested by golden generated-source tests and compile checks (ADR 0020).
/// </summary>
[TestClass]
public sealed class StringCatalogGeneratorTests
{
    private const string Locales = """[assembly: DotNetGE.Localisation.GameLocales("en", "fr", Default = "en")]""";

    private static ContentFile[] Tables() =>
    [
        new ContentFile(CatalogHarness.Path("ui.en.strings"), "# main menu\nmenu.start = Start game\nmenu.quit = Quit\nscore = Score: {$points :number}\n"),
        new ContentFile(CatalogHarness.Path("ui.fr.strings"), "menu.start = Commencer\nmenu.quit = Quitter\nscore = Score : {$points :number}\n"),
        new ContentFile(CatalogHarness.Path("dialogue/intro.en.strings"), "greeting = Hello {$name}\n"),
        new ContentFile(CatalogHarness.Path("dialogue/intro.fr.strings"), "greeting = Bonjour {$name}\n"),
    ];

    [TestMethod]
    public void The_catalogue_has_a_typed_key_per_key_of_the_default_locale()
    {
        var run = Run(Tables());

        Assert.AreEqual(0, run.CompilationErrors.Length, string.Join("\n", run.CompilationErrors));
        Assert.AreEqual(0, run.GeneratorDiagnostics.Length, string.Join("\n", run.GeneratorDiagnostics));
        CatalogHarness.AssertGolden("StringCatalog.g.cs.txt", run.Sources["DotNetGE.Strings.g.cs"]);
    }

    [TestMethod]
    public void A_missing_String_Table_key_is_a_compile_error()
    {
        var run = Run(Tables(), "namespace Game { public static class Use { public static readonly DotNetGE.Localisation.StringKey Key = Sample.Strings.Ui.MenuContinue; } }");

        Assert.IsTrue(run.CompilationErrors.Any(e => e.Id == "CS0117" && e.GetMessage().Contains("MenuContinue", StringComparison.Ordinal)), string.Join("\n", run.CompilationErrors));
    }

    [TestMethod]
    public void A_missing_String_Table_is_a_compile_error()
    {
        var run = Run(Tables(), "namespace Game { public static class Use { public static readonly DotNetGE.Localisation.StringKey Key = Sample.Strings.Shop.Buy; } }");

        Assert.IsTrue(run.CompilationErrors.Any(e => e.Id == "CS0117" && e.GetMessage().Contains("Shop", StringComparison.Ordinal)), string.Join("\n", run.CompilationErrors));
    }

    [TestMethod]
    public void A_key_that_exists_compiles_and_holds_the_id_the_runtime_computes()
    {
        var run = Run(Tables(), "namespace Game { public static class Use { public static readonly DotNetGE.Localisation.StringKey Key = Sample.Strings.Ui.MenuStart; } }");

        Assert.AreEqual(0, run.CompilationErrors.Length, string.Join("\n", run.CompilationErrors));
        var key = (StringKey)run.Load().GetType("Game.Use")!.GetField("Key")!.GetValue(null)!;
        Assert.AreEqual(new StringKey("ui", "menu.start"), key);
        Assert.AreEqual(new StringKey("ui", "menu.start").Id, key.Id);
        Assert.AreNotEqual(new StringKey("ui", "menu.quit").Id, key.Id);
    }

    [TestMethod]
    public void The_order_the_build_lists_the_files_in_does_not_change_the_generated_source()
    {
        var forward = Run(Tables()).Sources["DotNetGE.Strings.g.cs"];
        var backward = Run(Tables().Reverse().ToArray()).Sources["DotNetGE.Strings.g.cs"];

        Assert.AreEqual(forward, backward);
    }

    [TestMethod]
    public void A_key_that_only_a_non_default_locale_has_is_an_error()
    {
        var run = Run(
        [
            new ContentFile(CatalogHarness.Path("ui.en.strings"), "menu.start = Start\n"),
            new ContentFile(CatalogHarness.Path("ui.fr.strings"), "menu.start = Commencer\nextra = En plus\n"),
        ]);

        Assert.IsTrue(run.GeneratorDiagnostics.Any(d => d.Id == "DNGELO001" && d.Severity == DiagnosticSeverity.Error && d.GetMessage().Contains("'extra'", StringComparison.Ordinal)), string.Join("\n", run.GeneratorDiagnostics));
    }

    [TestMethod]
    public void A_key_that_a_non_default_locale_lacks_is_a_warning_and_the_catalogue_still_has_it()
    {
        var run = Run(
        [
            new ContentFile(CatalogHarness.Path("ui.en.strings"), "menu.start = Start\nmenu.quit = Quit\n"),
            new ContentFile(CatalogHarness.Path("ui.fr.strings"), "menu.start = Commencer\n"),
        ]);

        var warning = run.GeneratorDiagnostics.Single(d => d.Id == "DNGELO002");
        Assert.AreEqual(DiagnosticSeverity.Warning, warning.Descriptor.DefaultSeverity, "the game's build escalates warnings with TreatWarningsAsErrors; the generator reports a warning");
        StringAssert.Contains(warning.GetMessage(), "'menu.quit'");
        StringAssert.Contains(run.Sources["DotNetGE.Strings.g.cs"], "MenuQuit");
    }

    [TestMethod]
    public void A_declared_locale_without_a_file_for_a_table_is_a_warning()
    {
        var run = Run([new ContentFile(CatalogHarness.Path("ui.en.strings"), "menu.start = Start\n")]);

        Assert.IsTrue(run.GeneratorDiagnostics.Any(d => d.Id == "DNGELO008" && d.Descriptor.DefaultSeverity == DiagnosticSeverity.Warning), string.Join("\n", run.GeneratorDiagnostics));
    }

    [TestMethod]
    public void A_locale_that_GameLocales_does_not_list_is_an_error()
    {
        var run = Run([new ContentFile(CatalogHarness.Path("ui.en.strings"), "menu.start = Start\n"), new ContentFile(CatalogHarness.Path("ui.de.strings"), "menu.start = Start\n")]);

        Assert.IsTrue(run.GeneratorDiagnostics.Any(d => d.Id == "DNGELO005" && d.Severity == DiagnosticSeverity.Error), string.Join("\n", run.GeneratorDiagnostics));
    }

    [TestMethod]
    public void A_table_without_a_file_in_the_default_locale_is_an_error()
    {
        var run = Run([new ContentFile(CatalogHarness.Path("ui.fr.strings"), "menu.start = Commencer\n")]);

        Assert.IsTrue(run.GeneratorDiagnostics.Any(d => d.Id == "DNGELO007" && d.Severity == DiagnosticSeverity.Error), string.Join("\n", run.GeneratorDiagnostics));
    }

    [TestMethod]
    [DataRow("menu start = Start", "DNGELO003")]
    [DataRow("= Start", "DNGELO003")]
    [DataRow("menu..start = Start", "DNGELO003")]
    [DataRow("menu.start = A\nmenu.start = B", "DNGELO003")]
    [DataRow("menu.sta$rt = A", "DNGELO003")]
    public void A_malformed_or_repeated_line_is_an_error(string text, string id)
    {
        var run = Run([new ContentFile(CatalogHarness.Path("ui.en.strings"), text + "\n"), new ContentFile(CatalogHarness.Path("ui.fr.strings"), "\n")]);

        Assert.IsTrue(run.GeneratorDiagnostics.Any(d => d.Id == id && d.Severity == DiagnosticSeverity.Error), string.Join("\n", run.GeneratorDiagnostics));
    }

    [TestMethod]
    public void A_file_that_is_not_named_table_dot_locale_dot_strings_is_an_error()
    {
        var run = Run([new ContentFile(CatalogHarness.Path("ui.strings"), "menu.start = Start\n")]);

        Assert.IsTrue(run.GeneratorDiagnostics.Any(d => d.Id == "DNGELO006"), string.Join("\n", run.GeneratorDiagnostics));
    }

    [TestMethod]
    public void Two_keys_that_make_the_same_C_identifier_are_an_error()
    {
        var run = Run([new ContentFile(CatalogHarness.Path("ui.en.strings"), "menu.start = A\nmenu-start = B\n"), new ContentFile(CatalogHarness.Path("ui.fr.strings"), "menu.start = A\nmenu-start = B\n")]);

        Assert.IsTrue(run.GeneratorDiagnostics.Any(d => d.Id == "DNGELO004" && d.Severity == DiagnosticSeverity.Error), string.Join("\n", run.GeneratorDiagnostics));
    }

    [TestMethod]
    public void Without_String_Tables_there_is_no_catalogue()
    {
        var run = Run([new ContentFile(CatalogHarness.Path("textures/hero.png"))]);

        Assert.AreEqual(0, run.Sources.Count);
    }

    [TestMethod]
    public void The_default_locale_is_the_first_listed_when_Default_is_not_given()
    {
        var run = Run(
            [new ContentFile(CatalogHarness.Path("ui.fr.strings"), "menu.start = Commencer\n"), new ContentFile(CatalogHarness.Path("ui.en.strings"), "menu.start = Start\nextra = X\n")],
            locales: """[assembly: DotNetGE.Localisation.GameLocales("fr", "en")]""");

        Assert.IsTrue(run.GeneratorDiagnostics.Any(d => d.Id == "DNGELO001" && d.GetMessage().Contains("'extra'", StringComparison.Ordinal)), string.Join("\n", run.GeneratorDiagnostics));
    }

    private static CatalogRun Run(IEnumerable<ContentFile> files, string gameCode = "", string locales = Locales)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(System.IO.Path.PathSeparator)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .Append(MetadataReference.CreateFromFile(typeof(StringKey).Assembly.Location))
            .ToList();
        var compilation = CSharpCompilation.Create(
            "Sample",
            [CSharpSyntaxTree.ParseText(locales), CSharpSyntaxTree.ParseText(gameCode)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, generalDiagnosticOption: ReportDiagnostic.Error));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new StringCatalogGenerator().AsSourceGenerator()],
            files,
            parseOptions: null,
            optionsProvider: new FixedOptions(CatalogHarness.ContentRoot, "Sample"));
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);

        var sources = driver.GetRunResult().Results
            .SelectMany(r => r.GeneratedSources)
            .ToDictionary(s => s.HintName, s => s.SourceText.ToString().Replace("\r\n", "\n", StringComparison.Ordinal));
        var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error && d.Id != "CS8019").ToImmutableArray();
        return new CatalogRun(diagnostics, errors, sources, output);
    }
}

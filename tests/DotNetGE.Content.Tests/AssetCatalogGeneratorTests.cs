using System;
using System.Linq;
using System.Reflection;
using DotNetGE.Assets;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Tests.Content;

/// <summary>
/// The Asset catalog generator (ADR 0017): typed <c>AssetRef&lt;T&gt;</c> constants from the content folder, so a wrong Asset type is a compile error and a
/// reference is the same value after every rebuild. Source generators are tested by golden generated-source tests (ADR 0020).
/// </summary>
[TestClass]
public sealed class AssetCatalogGeneratorTests
{
    private static ContentFile[] Game() =>
    [
        new ContentFile(CatalogHarness.Path("content.assetmap"), "// extension = runtime type\n.png = Game.Texture\n.ogg = Game.Sound\n"),
        new ContentFile(CatalogHarness.Path("textures/hero.png")),
        new ContentFile(CatalogHarness.Path("textures/ground-tile.png")),
        new ContentFile(CatalogHarness.Path("sounds/jump.ogg")),
        new ContentFile(CatalogHarness.Path("notes/readme.txt")),
        new ContentFile(CatalogHarness.Path("boot.set"), "textures/hero.png\n"),
        new ContentFile(CatalogHarness.Path("levels/level-1.set"), "textures/\n"),
    ];

    [TestMethod]
    public void The_catalog_has_a_typed_reference_per_Asset_and_a_reference_per_Set()
    {
        var run = CatalogHarness.Run(Game());

        Assert.AreEqual(0, run.GeneratorDiagnostics.Length, string.Join(Environment.NewLine, run.GeneratorDiagnostics));
        Assert.AreEqual(0, run.CompilationErrors.Length, string.Join(Environment.NewLine, run.CompilationErrors));
        CatalogHarness.AssertGolden("AssetCatalog.Game.g.cs.txt", run.Catalog);
    }

    [TestMethod]
    public void A_reference_holds_the_Asset_Id_the_runtime_computes_for_the_path()
    {
        var assembly = CatalogHarness.Run(Game()).Load();

        var heroId = IdOf(assembly, "AssetCatalog", "TexturesHero");
        var jumpId = IdOf(assembly, "AssetCatalog", "SoundsJump");
        var bootId = IdOf(assembly, "AssetSets", "Boot");
        var levelId = IdOf(assembly, "AssetSets", "LevelsLevel1");

        Assert.AreEqual(AssetId.FromPath("textures/hero.png"), heroId);
        Assert.AreEqual(AssetId.FromPath("sounds/jump.ogg"), jumpId);
        Assert.AreEqual(AssetId.FromPath("boot.set"), bootId);
        Assert.AreEqual(AssetId.FromPath("levels/level-1.set"), levelId);
    }

    [TestMethod]
    public void A_reference_is_the_same_value_after_a_rebuild_with_other_content_added_and_removed()
    {
        var before = CatalogHarness.Run(Game()).Load();
        var changed = Game()
            .Where(f => !f.Path.EndsWith("jump.ogg", StringComparison.Ordinal))
            .Append(new ContentFile(CatalogHarness.Path("textures/new-thing.png")))
            .Append(new ContentFile(CatalogHarness.Path("sounds/zap.ogg")))
            .ToArray();
        var after = CatalogHarness.Run(changed).Load();

        Assert.AreEqual(IdOf(before, "AssetCatalog", "TexturesHero"), IdOf(after, "AssetCatalog", "TexturesHero"));
        Assert.AreEqual(IdOf(before, "AssetSets", "Boot"), IdOf(after, "AssetSets", "Boot"));
        Assert.IsNotNull(after.GetType("Sample.AssetCatalog")!.GetField("SoundsZap"));
        Assert.IsNull(after.GetType("Sample.AssetCatalog")!.GetField("SoundsJump"));
    }

    [TestMethod]
    public void The_order_the_build_lists_the_files_in_does_not_change_the_generated_source()
    {
        var forward = CatalogHarness.Run(Game()).Catalog;
        var backward = CatalogHarness.Run(Game().Reverse().ToArray()).Catalog;

        Assert.AreEqual(forward, backward);
    }

    [TestMethod]
    public void A_wrong_Asset_type_is_a_compile_error()
    {
        var run = CatalogHarness.Run(
            Game(),
            """
            namespace Sample
            {
                public static class Uses
                {
                    public static DotNetGE.Assets.AssetRef<Game.Texture> Fine = AssetCatalog.TexturesHero;
                    public static DotNetGE.Assets.AssetRef<Game.Sound> Wrong = AssetCatalog.TexturesHero;
                }
            }
            """);

        Assert.AreEqual(0, run.GeneratorDiagnostics.Length);
        var error = run.CompilationErrors.Single();
        Assert.AreEqual("CS0029", error.Id);
        StringAssert.Contains(error.GetMessage(), "AssetRef<Game.Texture>");
    }

    [TestMethod]
    public void A_Set_reference_cannot_stand_in_for_an_Asset_reference()
    {
        var run = CatalogHarness.Run(
            Game(),
            """
            namespace Sample
            {
                public static class Uses
                {
                    public static DotNetGE.Assets.AssetRef<Game.Texture> Wrong = AssetSets.Boot;
                }
            }
            """);

        Assert.AreEqual("CS0029", run.CompilationErrors.Single().Id);
    }

    [TestMethod]
    public void Files_whose_extension_the_map_does_not_name_get_no_reference()
    {
        var run = CatalogHarness.Run(Game());

        StringAssert.DoesNotMatch(run.Catalog, new System.Text.RegularExpressions.Regex("Readme"));
    }

    [TestMethod]
    public void Without_content_there_is_no_catalog()
    {
        var run = CatalogHarness.Run([]);

        Assert.AreEqual(0, run.Sources.Count);
        Assert.AreEqual(0, run.GeneratorDiagnostics.Length);
    }

    [TestMethod]
    public void Paths_are_taken_relative_to_the_content_root_and_a_file_outside_it_is_ignored()
    {
        var run = CatalogHarness.Run(
        [
            new ContentFile(CatalogHarness.Path("content.assetmap"), ".png = Game.Texture"),
            new ContentFile("C:/proj/other/stray.png"),
            new ContentFile(CatalogHarness.Path("a/b.png")),
        ]);

        StringAssert.Contains(run.Catalog, "AB");
        StringAssert.DoesNotMatch(run.Catalog, new System.Text.RegularExpressions.Regex("Stray"));
    }

    [TestMethod]
    [DataRow("textures/hero.png", "textures/Hero.png", "DNGEAS002")]
    public void Two_paths_that_differ_only_in_case_are_an_error_naming_both(string first, string second, string id)
    {
        var run = CatalogHarness.Run(
        [
            new ContentFile(CatalogHarness.Path("content.assetmap"), ".png = Game.Texture"),
            new ContentFile(CatalogHarness.Path(first)),
            new ContentFile(CatalogHarness.Path(second)),
        ]);

        var diagnostic = run.GeneratorDiagnostics.Single();
        Assert.AreEqual(id, diagnostic.Id);
        var message = diagnostic.GetMessage();
        StringAssert.Contains(message, first);
        StringAssert.Contains(message, second);
    }

    [TestMethod]
    public void A_path_a_platform_cannot_store_is_an_error()
    {
        var run = CatalogHarness.Run(
        [
            new ContentFile(CatalogHarness.Path("content.assetmap"), ".png = Game.Texture"),
            new ContentFile(CatalogHarness.Path("textures/what?.png")),
        ]);

        Assert.AreEqual("DNGEAS001", run.GeneratorDiagnostics.Single().Id);
    }

    [TestMethod]
    public void Two_paths_that_make_the_same_C_identifier_are_an_error()
    {
        var run = CatalogHarness.Run(
        [
            new ContentFile(CatalogHarness.Path("content.assetmap"), ".png = Game.Texture"),
            new ContentFile(CatalogHarness.Path("a-b.png")),
            new ContentFile(CatalogHarness.Path("a_b.png")),
        ]);

        Assert.AreEqual("DNGEAS003", run.GeneratorDiagnostics.Single().Id);
    }

    [TestMethod]
    [DataRow("png = Game.Texture")]
    [DataRow(".png Game.Texture")]
    [DataRow(".png = ")]
    [DataRow(".png = Game.Texture\n.png = Game.Sound")]
    public void A_malformed_or_repeated_line_of_the_type_map_is_an_error(string map)
    {
        var run = CatalogHarness.Run(
        [
            new ContentFile(CatalogHarness.Path("content.assetmap"), map),
            new ContentFile(CatalogHarness.Path("a.png")),
        ]);

        Assert.AreEqual("DNGEAS004", run.GeneratorDiagnostics.First().Id);
    }

    [TestMethod]
    public void Names_that_start_with_a_digit_or_clash_with_keywords_still_compile()
    {
        var run = CatalogHarness.Run(
        [
            new ContentFile(CatalogHarness.Path("content.assetmap"), ".png = Game.Texture"),
            new ContentFile(CatalogHarness.Path("2d/class.png")),
        ]);

        Assert.AreEqual(0, run.GeneratorDiagnostics.Length);
        Assert.AreEqual(0, run.CompilationErrors.Length, string.Join(Environment.NewLine, run.CompilationErrors));
    }

    [TestMethod]
    public void The_catalog_is_in_the_root_namespace_or_the_assembly_name()
    {
        var withRoot = CatalogHarness.Run(Game(), rootNamespace: "My.Game");
        var withoutRoot = CatalogHarness.Run(Game(), rootNamespace: null);

        StringAssert.Contains(withRoot.Catalog, "namespace My.Game");
        StringAssert.Contains(withoutRoot.Catalog, "namespace Sample");
    }

    [TestMethod]
    public void A_decomposed_Unicode_path_gets_the_id_of_its_composed_form()
    {
        // "cafe" and a combining acute accent on disk (as macOS stores it) is the same Asset as "café" typed with the precomposed letter.
        var run = CatalogHarness.Run(
        [
            new ContentFile(CatalogHarness.Path("content.assetmap"), ".png = Game.Texture"),
            new ContentFile(CatalogHarness.Path("textures/café.png")),
        ]);

        Assert.AreEqual(0, run.GeneratorDiagnostics.Length, string.Join(Environment.NewLine, run.GeneratorDiagnostics));
        var assembly = run.Load();
        Assert.AreEqual(AssetId.FromPath("textures/café.png"), IdOf(assembly, "AssetCatalog", "TexturesCafé"));
        Assert.AreEqual(AssetId.FromPath("textures/café.png"), AssetId.FromPath("textures/café.png"));
    }

    private static AssetId IdOf(Assembly assembly, string type, string member)
    {
        var holder = assembly.GetType("Sample." + type)!;
        var value = holder.GetField(member)!.GetValue(null)!;
        var id = value.GetType().GetProperty("Id")!.GetValue(value)!;
        return (AssetId)id;
    }
}

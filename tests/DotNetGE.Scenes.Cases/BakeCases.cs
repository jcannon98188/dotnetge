using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DotNetGE.Ecs;
using DotNetGE.Scenes;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Scenes.Cases;

/// <summary>The Scene bake after the C# compile (ADR 0023): a Scene that names something the game does not have fails with a named diagnostic, and the bake is byte-identical every time.</summary>
public static class BakeCases
{
    private const string Hero = """
        {
          "entities": [
            { "name": "hero", "components": { "@Spot": { "X": 3, "Y": -4 }, "@Light": { "Intensity": 1.5, "Mode": 2, "Range": { "Min": 1, "Max": 9 } }, "@Marker": {} } },
            { "name": "hat", "parent": "hero", "components": { "@Label": { "Title": "Hat", "Icon": "textures/hat.png" }, "@Follows": { "Target": "hero" } } },
          ],
        }
        """;

    private const string Torch = """
        {
          "entities": [
            { "name": "stick", "components": { "@Spot": { "X": 10 } } },
            { "name": "flame", "parent": "stick", "components": { "@Light": { "Intensity": 1 } } },
          ],
        }
        """;

    private static SceneBakeResult Bake(string text, params (string Path, string Text)[] others)
    {
        var project = new Project().Add("scenes/test.scene", text);
        foreach (var (path, other) in others)
        {
            project.Add(path, other);
        }

        return project.TryBake("scenes/test.scene");
    }

    private static SceneDiagnostic Diagnose(string text, params (string Path, string Text)[] others) => Harness.FirstDiagnostic(Bake(text, others));

    private static void Names(SceneDiagnostic diagnostic, string code, params string[] words)
    {
        Assert.Equal(code, diagnostic.Code);
        Assert.Equal("scenes/test.scene", diagnostic.Scene);
        foreach (var word in words)
        {
            Assert.True(diagnostic.Message.Contains(word, StringComparison.Ordinal), "the message names '" + word + "': " + diagnostic.Message);
        }

        Assert.True(diagnostic.ToString().StartsWith(code + ": scenes/test.scene: ", StringComparison.Ordinal), diagnostic.ToString());
    }

    // The named diagnostics.

    [Case]
    public static void A_Scene_that_names_a_missing_Component_type_fails_the_bake_with_a_named_diagnostic()
    {
        var result = Bake("""{ "entities": [ { "name": "a", "components": { "@Spot": { "X": 1 }, "@Missing": { "X": 1 } } } ] }""");

        Assert.False(result.Succeeded);
        Assert.Equal(0, result.Bytes.Length);
        Assert.Equal(1, result.Diagnostics.Count);
        Names(result.Diagnostics[0], "DNGESC002", "DotNetGE.Scenes.Cases.Missing", "a");
        Assert.Equal("DNGESC002", SceneDiagnostic.UnknownComponentType);
    }

    [Case]
    public static void A_Scene_that_names_a_missing_Component_type_in_an_override_fails_the_bake()
    {
        var text = """{ "entities": [ { "name": "t", "scene": "scenes/torch.scene", "overrides": [ { "entity": "flame", "component": "@Missing", "field": "X", "value": 1 } ] } ] }""";

        var diagnostic = Diagnose(text, ("scenes/torch.scene", Torch));

        Names(diagnostic, "DNGESC002", "DotNetGE.Scenes.Cases.Missing");
    }

    [Case]
    public static void Every_problem_of_a_Scene_is_reported_and_not_only_the_first()
    {
        var result = Bake("""{ "entities": [ { "name": "a", "components": { "@Missing": {} } }, { "name": "b", "components": { "@AlsoMissing": {}, "@Spot": { "Z": 1 } } } ] }""");

        Assert.False(result.Succeeded);
        Assert.SequenceEqual(new[] { "DNGESC002", "DNGESC002", "DNGESC003" }, result.Diagnostics.Select(d => d.Code).ToArray());
    }

    [Case]
    public static void A_field_the_Component_does_not_have_is_named()
    {
        Names(Diagnose("""{ "entities": [ { "name": "a", "components": { "@Spot": { "Z": 1 } } } ] }"""), "DNGESC003", "Z", "DotNetGE.Scenes.Cases.Spot");
    }

    [Case]
    public static void A_value_that_does_not_fit_its_field_is_named()
    {
        Names(Diagnose("""{ "entities": [ { "name": "a", "components": { "@Spot": { "X": "far" } } } ] }"""), "DNGESC004", "X");
        Names(Diagnose("""{ "entities": [ { "name": "a", "components": { "@Spot": { "X": 99999999999 } } } ] }"""), "DNGESC004", "X");
        Names(Diagnose("""{ "entities": [ { "name": "a", "components": { "@Spot": { "X": 1.5 } } } ] }"""), "DNGESC004", "X");
    }

    [Case]
    public static void Two_Entities_with_one_name_are_named()
    {
        Names(Diagnose("""{ "entities": [ { "name": "a" }, { "name": "a" } ] }"""), "DNGESC005", "a");
    }

    [Case]
    public static void A_parent_the_Scene_does_not_have_is_named()
    {
        Names(Diagnose("""{ "entities": [ { "name": "a", "parent": "ghost" } ] }"""), "DNGESC006", "ghost");
    }

    [Case]
    public static void An_Entity_field_that_names_a_missing_Entity_is_named()
    {
        Names(Diagnose("""{ "entities": [ { "name": "a", "components": { "@Follows": { "Target": "ghost" } } } ] }"""), "DNGESC006", "ghost");
    }

    [Case]
    public static void A_nested_Scene_that_does_not_exist_is_named()
    {
        Names(Diagnose("""{ "entities": [ { "name": "t", "scene": "scenes/ghost.scene" } ] }"""), "DNGESC007", "scenes/ghost.scene");
    }

    [Case]
    public static void Scenes_that_nest_each_other_are_a_named_cycle()
    {
        var other = """{ "entities": [ { "name": "again", "scene": "scenes/test.scene" } ] }""";

        var diagnostic = Diagnose("""{ "entities": [ { "name": "other", "scene": "scenes/other.scene" } ] }""", ("scenes/other.scene", other));

        Assert.Equal("DNGESC008", diagnostic.Code);
        Assert.True(diagnostic.Message.Contains("scenes/test.scene", StringComparison.Ordinal), "the message names the Scene that closes the loop: " + diagnostic.Message);
    }

    [Case]
    public static void An_override_cannot_add_a_Component_or_name_an_Entity_the_nested_Scene_does_not_have()
    {
        var onMissingComponent = """{ "entities": [ { "name": "t", "scene": "scenes/torch.scene", "overrides": [ { "entity": "flame", "component": "@Marker", "field": "X", "value": 1 } ] } ] }""";
        var onMissingEntity = """{ "entities": [ { "name": "t", "scene": "scenes/torch.scene", "overrides": [ { "entity": "smoke", "component": "@Light", "field": "Intensity", "value": 1 } ] } ] }""";

        Names(Diagnose(onMissingComponent, ("scenes/torch.scene", Torch)), "DNGESC009", "flame", "DotNetGE.Scenes.Cases.Marker");
        Names(Diagnose(onMissingEntity, ("scenes/torch.scene", Torch)), "DNGESC009", "smoke");
    }

    [Case]
    public static void An_override_value_that_does_not_fit_the_field_is_named()
    {
        var text = """{ "entities": [ { "name": "t", "scene": "scenes/torch.scene", "overrides": [ { "entity": "flame", "component": "@Light", "field": "Intensity", "value": "bright" } ] } ] }""";

        Names(Diagnose(text, ("scenes/torch.scene", Torch)), "DNGESC004", "Intensity");
    }

    [Case]
    public static void An_Entity_that_lists_a_Component_twice_is_named()
    {
        Names(Diagnose("""{ "entities": [ { "name": "a", "components": { "@Spot": { "X": 1 }, "@Spot": { "X": 2 } } } ] }"""), "DNGESC010", "DotNetGE.Scenes.Cases.Spot");
    }

    [Case]
    public static void Entities_that_are_each_others_parents_are_named()
    {
        Names(Diagnose("""{ "entities": [ { "name": "a", "parent": "b" }, { "name": "b", "parent": "a" } ] }"""), "DNGESC011", "a");
    }

    [Case]
    public static void Scene_text_that_is_not_the_Scene_syntax_is_a_syntax_diagnostic()
    {
        Names(Diagnose("{ this is not json"), "DNGESC001");
        Names(Diagnose("[]"), "DNGESC001");
        Names(Diagnose("""{ "things": [] }"""), "DNGESC001", "things");
        Names(Diagnose("""{ "entities": [ { "name": 3 } ] }"""), "DNGESC001", "entities[0]");
    }

    // Byte-identical bakes.

    [Case]
    public static void Baking_a_Scene_again_gives_identical_bytes()
    {
        var first = new Project().Add("scenes/hero.scene", Hero).Bake("scenes/hero.scene");
        var second = new Project().Add("scenes/hero.scene", Hero).Bake("scenes/hero.scene");
        var third = new Project().Add("scenes/hero.scene", Hero).Bake("scenes/hero.scene");

        Assert.True(first.Bytes.Length > 0, "a baked Scene is not empty");
        Assert.SequenceEqual(first.Bytes, second.Bytes);
        Assert.SequenceEqual(first.Bytes, third.Bytes);
        Assert.SequenceEqual(first.ReferenceDependencies, second.ReferenceDependencies);
    }

    [Case]
    public static void Baking_nested_Scenes_again_gives_identical_bytes_whatever_order_they_were_added_in()
    {
        var one = new Project().Add("scenes/torch.scene", Torch).Add("scenes/test.scene", """{ "entities": [ { "name": "t", "scene": "scenes/torch.scene", "overrides": [ { "entity": "flame", "component": "@Light", "field": "Intensity", "value": 3 } ] } ] }""");
        var two = new Project().Add("scenes/test.scene", """{ "entities": [ { "name": "t", "scene": "scenes/torch.scene", "overrides": [ { "entity": "flame", "component": "@Light", "field": "Intensity", "value": 3 } ] } ] }""").Add("scenes/torch.scene", Torch);

        Assert.SequenceEqual(one.Bake("scenes/test.scene").Bytes, two.Bake("scenes/test.scene").Bytes);
    }

    [Case]
    public static void The_bytes_depend_on_what_the_Scene_says_and_not_on_how_the_text_is_laid_out()
    {
        var plain = new Project().Add("scenes/a.scene", """{ "entities": [ { "name": "a", "components": { "@Spot": { "X": 3, "Y": -4 } } } ] }""").Bake("scenes/a.scene");
        var reordered = new Project().Add("scenes/a.scene", """
            {
              // a comment, a different order of fields and a trailing comma
              "entities": [
                { "components": { "@Spot": { "Y": -4, "X": 3, }, }, "name": "a" },
              ],
            }
            """).Bake("scenes/a.scene");
        var changed = new Project().Add("scenes/a.scene", """{ "entities": [ { "name": "a", "components": { "@Spot": { "X": 3, "Y": 4 } } } ] }""").Bake("scenes/a.scene");

        Assert.SequenceEqual(plain.Bytes, reordered.Bytes);
        Assert.False(plain.Bytes.AsSpan().SequenceEqual(changed.Bytes), "another value is other bytes");
    }

    [Case]
    public static void A_Scene_built_in_C_bakes_to_the_same_bytes_as_the_same_Scene_in_text()
    {
        var builder = new SceneBuilder();
        builder.Entity("hero")
            .Add(new Spot { X = 3, Y = -4 })
            .Add(new Light { Intensity = 1.5f, Mode = Mode.Alert, Range = new Pair { Min = 1, Max = 9 } })
            .Add<Marker>();
        builder.Entity("hat", parent: "hero")
            .Set(Project.Namespace + "Label", "Title", "Hat")
            .Set(Project.Namespace + "Label", "Icon", "textures/hat.png")
            .Set(Project.Namespace + "Follows", "Target", "hero");

        var fromCode = SceneBaker.Bake("scenes/hero.scene", builder.Document, Project.Catalog);
        var fromText = new Project().Add("scenes/hero.scene", Hero).Bake("scenes/hero.scene");
        var fromCanonicalText = SceneBaker.Bake("scenes/hero.scene", builder.ToText(), Project.Catalog);

        Assert.True(fromCode.Succeeded, string.Join("; ", fromCode.Diagnostics));
        Assert.SequenceEqual(fromText.Bytes, fromCode.Bytes);
        Assert.SequenceEqual(fromText.Bytes, fromCanonicalText.Bytes);
    }

    [Case]
    public static void Scene_text_reads_and_writes_back_to_the_same_text()
    {
        var diagnostics = new List<SceneDiagnostic>();
        Assert.True(SceneText.TryParse("scenes/hero.scene", Project.Expand(Hero), out var document, diagnostics));
        var written = SceneText.Write(document);

        Assert.True(SceneText.TryParse("scenes/hero.scene", written, out var again, diagnostics));

        Assert.Equal(0, diagnostics.Count);
        Assert.Equal(written, SceneText.Write(again));
        Assert.True(written.EndsWith("}\n", StringComparison.Ordinal), "the canonical text ends in one newline");
        Assert.False(written.Contains('\r'), "the canonical text has LF line ends on every platform");
    }

    [Case]
    public static void A_baked_Scene_lists_the_Assets_its_Components_refer_to()
    {
        var baked = new Project().Add("scenes/hero.scene", Hero).Bake("scenes/hero.scene");

        Assert.Equal(0, baked.DataDependencies.Count);
        Assert.SequenceEqual(new[] { DotNetGE.Assets.AssetId.FromPath("textures/hat.png") }, baked.ReferenceDependencies);
    }

    // Decoding against the compiled Components.

    [Case]
    public static void A_baked_Scene_does_not_decode_when_a_Component_it_uses_was_removed_from_the_game()
    {
        var baked = new Project().Add("scenes/hero.scene", Hero).Bake("scenes/hero.scene");
        var without = new ComponentCatalog(GeneratedComponents.All.Where(d => d.Name != Light.Descriptor.Name));

        var exception = Assert.Throws<InvalidDataException>(() => Scene.Decode(baked.Bytes, without));

        Assert.True(exception.Message.Contains(Light.Descriptor.Name, StringComparison.Ordinal), exception.Message);
    }

    [Case]
    public static void A_baked_Scene_does_not_decode_when_a_Component_it_uses_changed_layout()
    {
        var baked = new Project().Add("scenes/hero.scene", Hero).Bake("scenes/hero.scene");
        var changed = new ComponentDescriptor(Spot.Descriptor.StableId, Spot.Descriptor.Name, Spot.Descriptor.Size, false, null, [new ComponentField("X", 0, 4, ComponentFieldKind.Int32)], false);
        var descriptors = GeneratedComponents.All.Where(d => d.Name != Spot.Descriptor.Name).Append(changed);

        var exception = Assert.Throws<InvalidDataException>(() => Scene.Decode(baked.Bytes, new ComponentCatalog(descriptors)));

        Assert.True(exception.Message.Contains(Spot.Descriptor.Name, StringComparison.Ordinal), exception.Message);
    }

    [Case]
    public static void Bytes_that_are_not_a_baked_Scene_do_not_decode()
    {
        Assert.Throws<InvalidDataException>(() => Scene.Decode(new byte[] { 1, 2, 3 }, Project.Catalog));
        Assert.Throws<InvalidDataException>(() => Scene.Decode(new byte[64], Project.Catalog));
    }

    [Case]
    public static void The_catalog_finds_Components_by_name_and_id_and_always_has_the_engines_own()
    {
        Assert.True(Project.Catalog.TryGetByName(Spot.Descriptor.Name, out var byName));
        Assert.True(Project.Catalog.TryGetById(Spot.Descriptor.StableId, out var byId));
        Assert.True(ReferenceEquals(byName, byId));
        Assert.True(Project.Catalog.TryGetByName(ParentLink.Descriptor.Name, out _));
        Assert.True(Project.Catalog.TryGetByName(SceneRoot.Descriptor.Name, out _));
        Assert.False(Project.Catalog.TryGetByName("DotNetGE.Scenes.Cases.Missing", out _));
        var sameName = new ComponentDescriptor(1UL, Spot.Descriptor.Name, 0, true);
        Assert.Throws<ArgumentException>(() => new ComponentCatalog(new[] { Spot.Descriptor, sameName }));
    }
}

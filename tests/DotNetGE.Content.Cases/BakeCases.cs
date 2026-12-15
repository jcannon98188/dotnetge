using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Content.Build;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Content.Cases;

/// <summary>Baking content into Content Packs per Target Profile (ADR 0017).</summary>
public static class BakeCases
{
    [Case]
    public static void Re_baking_the_same_inputs_is_byte_identical()
    {
        var first = ContentBaker.Bake(Fixture.Request());
        var second = ContentBaker.Bake(Fixture.Request());

        AssertSameFiles(first, second);
    }

    [Case]
    public static void The_order_of_the_inputs_does_not_change_the_bytes()
    {
        var forward = ContentBaker.Bake(Fixture.Request());
        var shuffled = Fixture.Request();
        shuffled.Sources.Reverse();
        shuffled.Sets.Reverse();
        shuffled.Importers.Reverse();

        AssertSameFiles(forward, ContentBaker.Bake(shuffled));
    }

    [Case]
    public static void Every_Target_Profile_gets_its_own_packs_but_one_build_id()
    {
        var windows = ContentBaker.Bake(Fixture.Request("win-x64", stampProfile: true));
        var browser = ContentBaker.Bake(Fixture.Request("browser-wasm", stampProfile: true));

        Assert.Equal(windows.BuildId, browser.BuildId);
        Assert.False(windows.Files[windows.PackNames[0]].AsSpan().SequenceEqual(browser.Files[browser.PackNames[0]]), "the baked texture differs per profile, so the pack does");
        Assert.False(windows.Files[windows.ManifestName].AsSpan().SequenceEqual(browser.Files[browser.ManifestName]), "the manifest names its profile");
    }

    [Case]
    public static void The_build_id_changes_with_the_engine_version_an_importer_version_and_the_catalog()
    {
        var baseline = ContentBaker.Bake(Fixture.Request()).BuildId;

        Assert.NotEqual(baseline, ContentBaker.Bake(Fixture.Request(engineVersionPatch: 1)).BuildId);

        var newImporter = Fixture.Request();
        newImporter.Importers[0] = new TestImporter("texture", version: 2);
        Assert.NotEqual(baseline, ContentBaker.Bake(newImporter).BuildId);

        var moreContent = Fixture.Request();
        moreContent.Sources.Add(new ContentSource("audio/extra.wav", Fixture.Pattern(10, 3), "sound"));
        Assert.NotEqual(baseline, ContentBaker.Bake(moreContent).BuildId);
    }

    [Case]
    public static void The_boot_Set_is_laid_out_in_the_first_pack_and_each_Set_gets_the_rest_of_its_closure()
    {
        var result = ContentBaker.Bake(Fixture.Request());

        // boot.set: the texture. level1.set: the scene, its material (a reference the closure follows), the texture is already placed, and every sound in audio/.
        Assert.Equal(2, result.PackNames.Count);
        Assert.SequenceEqual(["textures/hero.png"], result.PackContents[0]);
        Assert.SequenceEqual(["audio/hit.wav", "audio/music/theme.wav", "materials/hero.material", "scenes/level1.scene"], result.PackContents[1].OrderBy(p => p, StringComparer.Ordinal));
        Assert.SequenceEqual(["audio/hit.wav", "audio/music/theme.wav", "materials/hero.material", "scenes/level1.scene", "textures/hero.png"], result.SetMembers["level1.set"].OrderBy(p => p, StringComparer.Ordinal));
    }

    [Case]
    public static void A_pack_is_split_when_it_would_pass_the_size_limit()
    {
        var request = Fixture.Request();
        request.MaxPackBytes = 2000;

        var result = ContentBaker.Bake(request);

        Assert.True(result.PackNames.Count > 2, "the 5000 byte sound and the 1000 byte one cannot share a 2000 byte pack with the rest");
        var all = result.PackContents.SelectMany(p => p).OrderBy(p => p, StringComparer.Ordinal).ToList();
        Assert.SequenceEqual(Fixture.Sources().Select(s => s.Path).OrderBy(p => p, StringComparer.Ordinal), all, "every Asset is in exactly one pack");
    }

    [Case]
    public static void Two_paths_that_differ_only_by_case_fail_the_build_naming_both()
    {
        var request = Fixture.Request();
        request.Sources.Add(new ContentSource("Textures/Hero.png", Fixture.Pattern(5, 5), "texture"));

        var error = Assert.Throws<BakeException>(() => ContentBaker.Bake(request));

        Assert.Equal("DNGEBK001", error.Diagnostics[0].Id);
        Assert.True(error.Diagnostics[0].Message.Contains("textures/hero.png", StringComparison.Ordinal) && error.Diagnostics[0].Message.Contains("Textures/Hero.png", StringComparison.Ordinal), error.Diagnostics[0].Message);
    }

    [Case]
    public static void A_path_that_is_invalid_on_a_V1_platform_fails_the_build()
    {
        var request = Fixture.Request();
        request.Sources.Add(new ContentSource("audio/what?.wav", Fixture.Pattern(5, 5), "sound"));

        var error = Assert.Throws<BakeException>(() => ContentBaker.Bake(request));

        Assert.Equal("DNGEBK002", error.Diagnostics[0].Id);
    }

    [Case]
    public static void An_Asset_with_no_importer_or_a_missing_dependency_or_a_Set_naming_nothing_fails_the_build()
    {
        var noImporter = Fixture.Request();
        noImporter.Sources.Add(new ContentSource("misc/thing.bin", Fixture.Pattern(5, 5), "mystery"));
        Assert.Equal("DNGEBK003", Assert.Throws<BakeException>(() => ContentBaker.Bake(noImporter)).Diagnostics[0].Id);

        var missingDependency = Fixture.Request();
        missingDependency.Sources.Add(new ContentSource("misc/thing.bin", Fixture.Pattern(5, 5), "sound", dataDependencies: ["nowhere.png"]));
        Assert.Equal("DNGEBK004", Assert.Throws<BakeException>(() => ContentBaker.Bake(missingDependency)).Diagnostics[0].Id);

        var badSet = Fixture.Request();
        badSet.Sets.Add(new AssetSetSource("bad.set", "nowhere.png\n"));
        Assert.Equal("DNGEBK005", Assert.Throws<BakeException>(() => ContentBaker.Bake(badSet)).Diagnostics[0].Id);
    }

    [Case]
    public static void Assets_that_need_each_others_data_fail_the_build_but_mutual_references_are_fine()
    {
        var cycle = Fixture.Request();
        cycle.Sources.Add(new ContentSource("misc/a.bin", Fixture.Pattern(5, 1), "sound", dataDependencies: ["misc/b.bin"]));
        cycle.Sources.Add(new ContentSource("misc/b.bin", Fixture.Pattern(5, 2), "sound", dataDependencies: ["misc/a.bin"]));
        var error = Assert.Throws<BakeException>(() => ContentBaker.Bake(cycle));
        Assert.Equal("DNGEBK010", error.Diagnostics[0].Id);
        Assert.True(error.Diagnostics[0].Message.Contains("misc/a.bin", StringComparison.Ordinal) && error.Diagnostics[0].Message.Contains("misc/b.bin", StringComparison.Ordinal), error.Diagnostics[0].Message);

        var references = Fixture.Request();
        references.Sources.Add(new ContentSource("misc/a.bin", Fixture.Pattern(5, 1), "sound", referenceDependencies: ["misc/b.bin"]));
        references.Sources.Add(new ContentSource("misc/b.bin", Fixture.Pattern(5, 2), "sound", referenceDependencies: ["misc/a.bin"]));
        Assert.NotNull(ContentBaker.Bake(references));
    }

    private static void AssertSameFiles(BakeResult expected, BakeResult actual)
    {
        Assert.Equal(expected.BuildId, actual.BuildId);
        Assert.SequenceEqual(expected.Files.Keys.OrderBy(k => k, StringComparer.Ordinal), actual.Files.Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var (name, bytes) in expected.Files)
        {
            Assert.True(bytes.AsSpan().SequenceEqual(actual.Files[name]), $"{name} differs between two bakes of the same inputs");
        }
    }
}

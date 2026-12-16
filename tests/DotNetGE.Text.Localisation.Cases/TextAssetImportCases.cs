using System;
using System.Collections.Generic;
using System.Text;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Localisation;
using DotNetGE.Testing.Cases;
using DotNetGE.Text.Fonts;

namespace DotNetGE.Text.Localisation.Cases;

/// <summary>
/// The text asset importers through the whole bake (ADR 0024, ADR 0017): a source file goes through <see cref="ContentBaker"/>, the baked pack is mounted on the
/// Asset Service and the runtime loader reads what the baker wrote. A malformed file fails the bake with a message naming the problem.
/// </summary>
public static class TextAssetImportCases
{
    private sealed class Passthrough(string kind) : IAssetImporter
    {
        public string Kind { get; } = kind;

        public int Version => 1;

        public byte[] Import(ImportContext context) => context.Source;
    }

    private static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);

    private static BakeRequest Request()
    {
        var request = new BakeRequest { TargetProfile = "test", EngineVersion = "0", TextureCompression = TextureCompression.None };
        request.Importers.Add(new StringTableImporter());
        request.Importers.Add(new FontFamilyImporter());
        request.Importers.Add(new FontStackImporter());
        request.Importers.Add(new Passthrough("font"));
        return request;
    }

    private static AssetService Mount(BakeResult baked)
    {
        var area = new ArrayArea();
        foreach (var file in baked.Files)
        {
            area.Add(file.Key, file.Value);
        }

        var assets = new AssetService(area);
        assets.RegisterLoader(new StringTableLoader());
        assets.RegisterLoader(new FontFamilyLoader());
        assets.RegisterLoader(new FontStackLoader());
        assets.Mount();
        Settle(assets);
        return assets;
    }

    private static void Settle(AssetService assets)
    {
        for (var pump = 0; pump < 200; pump++)
        {
            assets.Pump();
            if (assets.LoadingCount == 0 && assets.IsMountSettled)
            {
                return;
            }
        }

        throw new InvalidOperationException("The Asset Service did not settle.");
    }

    private static T Loaded<T>(AssetService assets, string path)
        where T : class
    {
        var reference = new AssetRef<T>(AssetId.FromPath(path));
        assets.Load(reference);
        Settle(assets);
        Assert.True(assets.TryGet(reference, out var asset), "'" + path + "' did not load: " + assets.GetStatus(reference));
        return asset!;
    }

    private static string FailureOf(BakeRequest request)
    {
        var error = Assert.Throws<BakeException>(() => ContentBaker.Bake(request));
        return error.Diagnostics[0].ToString();
    }

    [Case]
    public static void A_strings_source_bakes_to_a_table_the_loader_reads_by_typed_key()
    {
        var request = Request();
        request.Sources.Add(new ContentSource("dialogue/intro.fr.strings", Utf8("# intro\ngreeting = Bonjour {$name}\nfarewell = Au revoir\n"), "strings"));

        var assets = Mount(ContentBaker.Bake(request));
        var table = Loaded<StringTable>(assets, "dialogue/intro.fr.strings");

        Assert.Equal("dialogue/intro", table.Table);
        Assert.Equal("fr", table.Locale);
        Assert.Equal(2, table.Count);
        Assert.True(table.Contains(new StringKey("dialogue/intro", "greeting")));
        Assert.False(table.Contains(new StringKey("dialogue/intro", "missing")));
        Assert.True(table.TryGetSource(new StringKey("dialogue/intro", "farewell"), out var source));
        Assert.Equal("Au revoir", source);
    }

    [Case]
    public static void A_strings_source_with_bad_messages_fails_the_bake_and_names_every_problem_with_its_line()
    {
        var request = Request();
        request.Sources.Add(new ContentSource("ui.en.strings", Utf8("ok = fine\nbroken.one = {$count\nstill.ok = fine too\nbroken.two = {{ not closed\n"), "strings"));

        var message = FailureOf(request);

        Assert.True(message.Contains("2 problems", StringComparison.Ordinal), message);
        Assert.True(message.Contains("line 2", StringComparison.Ordinal) && message.Contains("broken.one", StringComparison.Ordinal), message);
        Assert.True(message.Contains("line 4", StringComparison.Ordinal) && message.Contains("broken.two", StringComparison.Ordinal), message);
        Assert.False(message.Contains("still.ok", StringComparison.Ordinal), message);
    }

    [Case]
    public static void A_strings_source_must_be_named_for_its_table_and_locale()
    {
        var request = Request();
        request.Sources.Add(new ContentSource("ui.strings", Utf8("a = b\n"), "strings"));

        var message = FailureOf(request);

        Assert.True(message.Contains("<table>.<locale>.strings", StringComparison.Ordinal), message);
    }

    [Case]
    public static void A_Font_Family_bakes_its_faces_and_the_loader_picks_the_nearest_by_the_CSS_rule()
    {
        var request = Request();
        foreach (var font in new[] { "light", "regular", "medium", "bold", "black", "italic" })
        {
            request.Sources.Add(new ContentSource("fonts/" + font + ".ttf", [1, 2, 3], "font"));
        }

        var family = "{ \"faces\": [\n"
            + "  { \"font\": \"fonts/light.ttf\", \"weight\": 300 },\n"
            + "  { \"font\": \"fonts/regular.ttf\" },\n"
            + "  { \"font\": \"fonts/medium.ttf\", \"weight\": 500 },\n"
            + "  { \"font\": \"fonts/bold.ttf\", \"weight\": 700, },\n"
            + "  { \"font\": \"fonts/black.ttf\", \"weight\": 900 },\n"
            + "  // the only italic\n"
            + "  { \"font\": \"fonts/italic.ttf\", \"weight\": 400, \"italic\": true },\n"
            + "] }";
        request.Sources.Add(new ContentSource("ui.fontfamily", Utf8(family), "fontfamily", referenceDependencies: ["fonts/light.ttf", "fonts/regular.ttf", "fonts/medium.ttf", "fonts/bold.ttf", "fonts/black.ttf", "fonts/italic.ttf"]));

        var assets = Mount(ContentBaker.Bake(request));
        var loaded = Loaded<FontFamily>(assets, "ui.fontfamily");

        Assert.Equal(6, loaded.Faces.Count);
        Assert.Equal(AssetId.FromPath("fonts/regular.ttf"), loaded.Pick(400, false).Font.Id);
        Assert.Equal(AssetId.FromPath("fonts/medium.ttf"), loaded.Pick(450, false).Font.Id);
        Assert.Equal(AssetId.FromPath("fonts/bold.ttf"), loaded.Pick(600, false).Font.Id);
        Assert.Equal(AssetId.FromPath("fonts/black.ttf"), loaded.Pick(800, false).Font.Id);
        Assert.Equal(AssetId.FromPath("fonts/black.ttf"), loaded.Pick(1000, false).Font.Id);
        Assert.Equal(AssetId.FromPath("fonts/light.ttf"), loaded.Pick(200, false).Font.Id);
        Assert.Equal(AssetId.FromPath("fonts/light.ttf"), loaded.Pick(350, false).Font.Id);
        Assert.Equal(AssetId.FromPath("fonts/italic.ttf"), loaded.Pick(700, true).Font.Id);
        Assert.False(loaded.Pick(400, false).Italic);
    }

    [Case]
    public static void A_Font_Family_without_an_italic_face_serves_its_upright_face_for_an_italic_request()
    {
        var request = Request();
        request.Sources.Add(new ContentSource("fonts/a.ttf", [1], "font"));
        request.Sources.Add(new ContentSource("fonts/b.ttf", [2], "font"));
        request.Sources.Add(new ContentSource("plain.fontfamily", Utf8("{ \"faces\": [ { \"font\": \"fonts/a.ttf\" }, { \"font\": \"fonts/b.ttf\", \"weight\": 700 } ] }"), "fontfamily", referenceDependencies: ["fonts/a.ttf", "fonts/b.ttf"]));

        var assets = Mount(ContentBaker.Bake(request));
        var family = Loaded<FontFamily>(assets, "plain.fontfamily");

        Assert.Equal(AssetId.FromPath("fonts/b.ttf"), family.Pick(700, true).Font.Id);
        Assert.False(family.Pick(700, true).Italic, "the engine never synthesises italic");
    }

    [Case]
    public static void A_Font_Stack_keeps_its_fallback_order_bare_fonts_and_locale_filters()
    {
        var request = Request();
        request.Sources.Add(new ContentSource("fonts/latin.ttf", [1], "font"));
        request.Sources.Add(new ContentSource("fonts/emoji.ttf", [2], "font"));
        request.Sources.Add(new ContentSource("fonts/noto.ttc", [3], "font", fragment: "NotoSansJP-Regular"));
        request.Sources.Add(new ContentSource("latin.fontfamily", Utf8("{ \"faces\": [ { \"font\": \"fonts/latin.ttf\" } ] }"), "fontfamily", referenceDependencies: ["fonts/latin.ttf"]));
        request.Sources.Add(new ContentSource("jp.fontfamily", Utf8("{ \"faces\": [ { \"font\": \"fonts/noto.ttc#NotoSansJP-Regular\" } ] }"), "fontfamily", referenceDependencies: ["fonts/noto.ttc#NotoSansJP-Regular"]));
        var stack = "{ \"fonts\": [ \"latin.fontfamily\", { \"path\": \"jp.fontfamily\", \"locales\": [\"ja\", \"zh-Hant\"] }, \"fonts/emoji.ttf\" ] }";
        request.Sources.Add(new ContentSource("ui.fontstack", Utf8(stack), "fontstack", referenceDependencies: ["latin.fontfamily", "jp.fontfamily", "fonts/emoji.ttf"]));

        var assets = Mount(ContentBaker.Bake(request));
        var loaded = Loaded<FontStack>(assets, "ui.fontstack");

        Assert.Equal(3, loaded.Entries.Count);
        Assert.False(loaded.Entries[0].IsBareFont);
        Assert.Equal(AssetId.FromPath("latin.fontfamily"), loaded.Entries[0].Asset);
        Assert.True(loaded.Entries[2].IsBareFont);
        Assert.Equal(AssetId.FromPath("fonts/emoji.ttf"), loaded.Entries[2].Asset);
        Assert.Equal(3, loaded.ForLocale("ja-JP").Count);
        Assert.Equal(2, loaded.ForLocale("en").Count);
        Assert.Equal(3, loaded.ForLocale("zh-Hant-TW").Count);
        Assert.Equal(2, loaded.ForLocale("zh-Hans").Count);
        Assert.Equal(3, loaded.ForLocale("JA_jp").Count);
        Assert.Equal(AssetId.FromPath("jp.fontfamily"), loaded.ForLocale("ja")[1].Asset);
    }

    [Case]
    public static void A_Font_Stack_that_names_something_else_than_a_family_or_a_font_fails_the_bake()
    {
        var request = Request();
        request.Sources.Add(new ContentSource("ui.fontstack", Utf8("{ \"fonts\": [ \"notes.txt\" ] }"), "fontstack"));

        var message = FailureOf(request);

        Assert.True(message.Contains("notes.txt", StringComparison.Ordinal) && message.Contains(".fontfamily", StringComparison.Ordinal), message);
    }

    [Case]
    public static void A_Font_Family_with_two_faces_of_one_weight_and_slant_or_a_bad_weight_fails_the_bake()
    {
        var twice = Request();
        twice.Sources.Add(new ContentSource("a.fontfamily", Utf8("{ \"faces\": [ { \"font\": \"fonts/a.ttf\" }, { \"font\": \"fonts/b.ttf\", \"weight\": 400 } ] }"), "fontfamily"));
        Assert.True(FailureOf(twice).Contains("weight 400", StringComparison.Ordinal));

        var heavy = Request();
        heavy.Sources.Add(new ContentSource("b.fontfamily", Utf8("{ \"faces\": [ { \"font\": \"fonts/a.ttf\", \"weight\": 1001 } ] }"), "fontfamily"));
        Assert.True(FailureOf(heavy).Contains("1 to 1000", StringComparison.Ordinal));

        var empty = Request();
        empty.Sources.Add(new ContentSource("c.fontfamily", Utf8("{ \"faces\": [] }"), "fontfamily"));
        Assert.True(FailureOf(empty).Contains("non-empty", StringComparison.Ordinal));

        var broken = Request();
        broken.Sources.Add(new ContentSource("d.fontfamily", Utf8("{ \"faces\": [ "), "fontfamily"));
        Assert.True(FailureOf(broken).Contains("JSON", StringComparison.Ordinal));
    }

    [Case]
    public static void A_font_sidecar_names_a_coverage_in_ranges_scripts_or_the_strings()
    {
        Assert.True(FontImportSettings.Parse("{}").IsWhole);
        Assert.True(FontImportSettings.Parse("{ \"coverage\": \"whole\" }").IsWhole);

        var fromStrings = FontImportSettings.Parse("{ \"coverage\": \"from-strings\" }");
        Assert.False(fromStrings.IsWhole);
        Assert.True(fromStrings.FromStrings);
        Assert.False(fromStrings.Covers('a'));
        var withText = fromStrings.WithCharactersOf(["abc", "\U0001F600"]);
        Assert.True(withText.Covers('b'));
        Assert.True(withText.Covers(0x1F600));
        Assert.False(withText.Covers('d'));

        var declared = FontImportSettings.Parse("{ \"coverage\": { \"ranges\": [\"U+0041-005A\", \"U+00E9\"], \"scripts\": [\"greek\"] } }");
        Assert.True(declared.Covers('Q'));
        Assert.True(declared.Covers(0x00E9));
        Assert.True(declared.Covers(0x03B1));
        Assert.False(declared.Covers('q'));
        Assert.False(declared.FromStrings);
    }

    [Case]
    public static void A_font_sidecar_with_an_unknown_script_an_empty_coverage_or_a_prebake_is_refused()
    {
        Assert.Throws<FormatException>(() => FontImportSettings.Parse("{ \"coverage\": { \"scripts\": [\"klingon\"] } }"));
        Assert.Throws<FormatException>(() => FontImportSettings.Parse("{ \"coverage\": { } }"));
        Assert.Throws<FormatException>(() => FontImportSettings.Parse("{ \"coverage\": { \"ranges\": [\"U+0050-0041\"] } }"));
        Assert.Throws<FormatException>(() => FontImportSettings.Parse("{ \"prebake\": { } }"));
        Assert.Throws<FormatException>(() => FontImportSettings.Parse("{ \"cover\": \"whole\" }"));
    }
}

using System;
using System.Collections.Generic;
using DotNetGE.Assets;
using DotNetGE.Localisation;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Text.Localisation.Cases;

/// <summary>The String Tables load as <c>strings</c> Assets through the Asset Service, and a locale change drives their loading and release (ADR 0017, ADR 0024).</summary>
public static class AssetStringTableCases
{
    private const ulong BuildId = 0x5354524E47UL;

    private sealed class ArrayArea : IContentArea
    {
        private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);

        public void Add(string name, byte[] data) => _files[name] = data;

        public IContentRead Read(string name, long offset, int length)
        {
            if (!_files.TryGetValue(name, out var file))
            {
                return new Done(null, "There is no file '" + name + "'.");
            }

            var count = length < 0 ? file.Length - (int)offset : length;
            var data = new byte[count];
            Array.Copy(file, (int)offset, data, 0, count);
            return new Done(data, string.Empty);
        }

        private sealed class Done(byte[]? data, string error) : IContentRead
        {
            public byte[] Data { get; } = data ?? [];

            public string Error { get; } = error;

            public ContentReadStatus Poll() => data is null ? ContentReadStatus.Failed : ContentReadStatus.Complete;
        }
    }

    private static byte[] Bake(string table, string locale, string text)
    {
        var problems = new List<KeyValuePair<int, string>>();
        return StringTableFormat.Write(table, locale, StringsFile.Parse(text, problems));
    }

    private static (AssetService Assets, string[] Paths) Mounted(params (string Path, string Table, string Locale, string Text)[] files)
    {
        var pack = new ContentPackBuilder(BuildId, 0);
        var paths = new string[files.Length];
        for (var i = 0; i < files.Length; i++)
        {
            paths[i] = files[i].Path;
            pack.Add(AssetId.FromPath(files[i].Path), "strings", Bake(files[i].Table, files[i].Locale, files[i].Text));
        }

        var packBytes = pack.Build();
        var manifest = new ContentManifestBuilder(BuildId, "test", "0");
        manifest.AddPack("strings.pack", packBytes);
        var area = new ArrayArea();
        area.Add("strings.pack", packBytes);
        area.Add(AssetService.ManifestName, manifest.Build());
        var assets = new AssetService(area);
        assets.RegisterLoader(new StringTableLoader());
        assets.Mount();
        return (assets, paths);
    }

    private static LocaleOutcome PumpUntilOutcome(AssetService assets, LocaleService service)
    {
        for (var frame = 0; frame < 200; frame++)
        {
            assets.Pump();
            var outcome = service.Update();
            if (outcome.Kind != LocaleOutcomeKind.None)
            {
                return outcome;
            }
        }

        return default;
    }

    [Case]
    public static void A_locale_loads_from_baked_strings_Assets_and_switches_when_all_its_tables_are_Ready()
    {
        var (assets, paths) = Mounted(
            ("ui.en.strings", "ui", "en", "menu.start = Start game\n"),
            ("ui.fr.strings", "ui", "fr", "menu.start = Commencer\n"),
            ("dialogue/intro.en.strings", "dialogue/intro", "en", "greeting = Hello {$name}\n"),
            ("dialogue/intro.fr.strings", "dialogue/intro", "fr", "greeting = Bonjour {$name}\n"));
        var source = new AssetStringTableSource(assets, paths);
        var service = new LocaleService(["en", "fr"], "en", source);
        Assert.Equal(LocaleOutcomeKind.None, service.Update().Kind);
        for (var frame = 0; frame < 50; frame++)
        {
            assets.Pump();
            service.Update();
        }

        var greeting = new StringKey("dialogue/intro", "greeting");
        var args = new Dictionary<string, object?> { ["name"] = "Sam" };
        Assert.Equal("Hello Sam", service.Resolve(greeting, args).Text);

        service.RequestChange("fr");
        var outcome = PumpUntilOutcome(assets, service);

        Assert.Equal(LocaleOutcomeKind.LocaleChanged, outcome.Kind, outcome.Message);
        Assert.Equal("Bonjour Sam", service.Resolve(greeting, args).Text);
        Assert.Equal("Commencer", service.Resolve(new StringKey("ui", "menu.start")).Text);

        service.RequestChange("en");
        Assert.Equal(LocaleOutcomeKind.LocaleChanged, PumpUntilOutcome(assets, service).Kind);
        Assert.Equal("Hello Sam", service.Resolve(greeting, args).Text);
        assets.Pump();
        Assert.Equal(0, assets.GetReferenceCount(AssetId.FromPath("ui.fr.strings")), "the locale that was left must be unloaded");
        service.Dispose();
    }

    [Case]
    public static void A_locale_with_a_table_that_is_not_in_the_pack_fails_the_change_and_keeps_the_current_locale()
    {
        var (assets, paths) = Mounted(("ui.en.strings", "ui", "en", "menu.start = Start game\n"));
        var source = new AssetStringTableSource(assets, [.. paths, "ui.fr.strings"]);
        var service = new LocaleService(["en", "fr"], "en", source);
        for (var frame = 0; frame < 50; frame++)
        {
            assets.Pump();
            service.Update();
        }

        service.RequestChange("fr");
        var outcome = PumpUntilOutcome(assets, service);

        Assert.Equal(LocaleOutcomeKind.LocaleChangeFailed, outcome.Kind);
        Assert.Equal("en", service.Current);
        Assert.Equal("Start game", service.Resolve(new StringKey("ui", "menu.start")).Text);
    }

    [Case]
    public static void A_path_that_is_not_a_String_Table_name_is_refused()
    {
        var (assets, _) = Mounted(("ui.en.strings", "ui", "en", "a = b\n"));

        Assert.Throws<ArgumentException>(() => new AssetStringTableSource(assets, ["ui.strings"]));
    }
}

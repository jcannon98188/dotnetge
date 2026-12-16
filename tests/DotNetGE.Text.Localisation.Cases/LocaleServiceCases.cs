using System;
using DotNetGE.Localisation;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Text.Localisation.Cases;

/// <summary>
/// AC2 of ticket 34 (ADR 0024): the locale changes at run time and text re-resolves without a restart. A change is a request that switches at one Frame
/// boundary once every String Table of the new locale is Ready, and reports <c>LocaleChanged</c> or <c>LocaleChangeFailed</c>.
/// </summary>
public static class LocaleServiceCases
{
    [Case]
    public static void A_locale_change_at_run_time_re_resolves_text_without_a_restart()
    {
        var source = LocaleFixtures.Source();
        var service = LocaleFixtures.Service(source);
        Assert.Equal("Start game", service.Resolve(LocaleFixtures.Start).Text);
        Assert.Equal("en", service.Current);
        var generation = service.Generation;

        service.RequestChange("fr");
        var outcome = service.Update();

        Assert.Equal(LocaleOutcomeKind.LocaleChanged, outcome.Kind);
        Assert.Equal("fr", outcome.Locale);
        Assert.Equal("en", outcome.Previous);
        Assert.Equal("fr", service.Current);
        Assert.Equal("Commencer", service.Resolve(LocaleFixtures.Start).Text);
        Assert.True(service.Generation != generation, "the generation must change so anything derived from resolved text knows it is stale");

        service.RequestChange("ja");
        Assert.Equal(LocaleOutcomeKind.LocaleChanged, service.Update().Kind);
        Assert.Equal("ゲーム開始", service.Resolve(LocaleFixtures.Start).Text);

        service.RequestChange("en");
        Assert.Equal(LocaleOutcomeKind.LocaleChanged, service.Update().Kind);
        Assert.Equal("Start game", service.Resolve(LocaleFixtures.Start).Text);
    }

    [Case]
    public static void A_change_waits_for_every_table_of_the_locale_so_a_half_loaded_language_is_never_shown()
    {
        var source = LocaleFixtures.Source();
        var service = LocaleFixtures.Service(source);
        source.SetState("fr", LocaleLoadState.Pending);

        service.RequestChange("fr");
        for (var frame = 0; frame < 3; frame++)
        {
            Assert.Equal(LocaleOutcomeKind.None, service.Update().Kind);
            Assert.Equal("Start game", service.Resolve(LocaleFixtures.Start).Text);
            Assert.True(service.IsChanging);
        }

        source.SetState("fr", LocaleLoadState.Ready);
        Assert.Equal(LocaleOutcomeKind.LocaleChanged, service.Update().Kind);
        Assert.Equal("Commencer", service.Resolve(LocaleFixtures.Start).Text);
        Assert.False(service.IsChanging);
        Assert.Equal(LocaleOutcomeKind.None, service.Update().Kind);
    }

    [Case]
    public static void A_locale_that_fails_to_load_reports_LocaleChangeFailed_and_leaves_the_current_locale()
    {
        var source = LocaleFixtures.Source();
        var service = LocaleFixtures.Service(source);
        service.RequestChange("fr");
        service.Update();
        var generation = service.Generation;
        source.SetState("ja", LocaleLoadState.Failed, "ui.ja.strings could not be read");

        service.RequestChange("ja");
        var outcome = service.Update();

        Assert.Equal(LocaleOutcomeKind.LocaleChangeFailed, outcome.Kind);
        Assert.Equal("ja", outcome.Locale);
        Assert.Equal("fr", outcome.Previous);
        Assert.Equal("ui.ja.strings could not be read", outcome.Message);
        Assert.Equal("fr", service.Current);
        Assert.Equal("Commencer", service.Resolve(LocaleFixtures.Start).Text);
        Assert.Equal(generation, service.Generation);
        Assert.Equal(0, source.Holds("ja"), "a failed locale's hold must be given back");
        Assert.Equal(LocaleOutcomeKind.None, service.Update().Kind);
    }

    [Case]
    public static void A_locale_the_game_does_not_support_is_a_failed_change()
    {
        var source = LocaleFixtures.Source();
        var service = LocaleFixtures.Service(source);

        service.RequestChange("de");
        var outcome = service.Update();

        Assert.Equal(LocaleOutcomeKind.LocaleChangeFailed, outcome.Kind);
        Assert.Equal("de", outcome.Locale);
        Assert.True(outcome.Message.Contains("not one of the game's locales", StringComparison.Ordinal), outcome.Message);
        Assert.Equal("en", service.Current);
        Assert.Equal(0, source.Holds("de"));
    }

    [Case]
    public static void A_newer_request_replaces_one_that_is_still_loading()
    {
        var source = LocaleFixtures.Source();
        var service = LocaleFixtures.Service(source);
        source.SetState("fr", LocaleLoadState.Pending);

        service.RequestChange("fr");
        service.Update();
        service.RequestChange("ja");
        var outcome = service.Update();

        Assert.Equal(LocaleOutcomeKind.LocaleChanged, outcome.Kind);
        Assert.Equal("ja", outcome.Locale);
        Assert.Equal(0, source.Holds("fr"), "the replaced request's hold must be given back");
        Assert.Equal(1, source.Holds("ja"));
    }

    [Case]
    public static void Asking_for_the_current_locale_changes_nothing()
    {
        var source = LocaleFixtures.Source();
        var service = LocaleFixtures.Service(source);
        var generation = service.Generation;

        service.RequestChange("EN");

        Assert.False(service.IsChanging);
        Assert.Equal(LocaleOutcomeKind.None, service.Update().Kind);
        Assert.Equal(generation, service.Generation);
    }

    [Case]
    public static void Holds_on_String_Tables_are_balanced_by_changes_and_Dispose()
    {
        var source = LocaleFixtures.Source();
        var service = LocaleFixtures.Service(source);
        Assert.Equal(1, source.Holds("en"), "the default locale is held for the life of the service");

        service.RequestChange("fr");
        service.Update();
        Assert.Equal(1, source.Holds("fr"));
        service.RequestChange("ja");
        service.Update();
        Assert.Equal(0, source.Holds("fr"), "the locale that was left must be released");
        Assert.Equal(1, source.Holds("ja"));
        service.RequestChange("en");
        service.Update();
        Assert.Equal(0, source.Holds("ja"));
        Assert.Equal(1, source.Holds("en"), "changing back to the default must not leak a second hold");

        service.RequestChange("fr");
        service.Update();
        service.Dispose();
        Assert.Equal(0, source.Holds("en"));
        Assert.Equal(0, source.Holds("fr"));
        Assert.Equal(0, source.Holds("ja"));
    }

    [Case]
    public static void The_start_up_locale_is_matched_from_the_platform_s_preferred_locales()
    {
        var source = LocaleFixtures.Source();
        var service = new LocaleService(LocaleFixtures.Supported, "en", source, ["fr-CA", "en-US"]);

        Assert.Equal("en", service.Current);
        var outcome = service.Update();

        Assert.Equal(LocaleOutcomeKind.LocaleChanged, outcome.Kind);
        Assert.Equal("fr", service.Current);
        Assert.Equal("Commencer", service.Resolve(LocaleFixtures.Start).Text);
    }

    [Case]
    public static void Preferred_locales_match_by_whole_tag_then_truncated_tag_then_language()
    {
        var supported = new[] { "en", "pt-PT", "zh-Hant", "fr" };

        Assert.Equal("fr", LocaleService.Match(["fr"], supported, "en"));
        Assert.Equal("fr", LocaleService.Match(["FR_ca"], supported, "en"), "tags compare without case and read _ as -");
        Assert.Equal("zh-Hant", LocaleService.Match(["zh-Hant-TW"], supported, "en"), "the end of the tag is cut off until a locale matches");
        Assert.Equal("pt-PT", LocaleService.Match(["pt-BR"], supported, "en"), "a locale of the same language is better than the default");
        Assert.Equal("fr", LocaleService.Match(["de", "fr", "en"], supported, "en"), "the first preferred locale that has a match wins");
        Assert.Equal("en", LocaleService.Match(["de", "ko"], supported, "en"), "no match is the default");
        Assert.Equal("en", LocaleService.Match([], supported, "en"));
    }

    [Case]
    public static void A_key_a_locale_lacks_falls_back_to_the_default_and_a_missing_key_is_visible()
    {
        var source = LocaleFixtures.Source();
        var service = LocaleFixtures.Service(source);
        service.RequestChange("fr");
        service.Update();

        Assert.Equal("Quit", service.Resolve(LocaleFixtures.Quit).Text);

        var missing = service.Resolve(new StringKey("ui", "nope"), null, out var problems);
        Assert.Equal("[ui:nope]", missing.Text);
        Assert.Equal(1, problems.Count);

        var noTable = service.Resolve(new StringKey("shop", "buy"), null, out _);
        Assert.Equal("[shop:buy]", noTable.Text);
    }

    [Case]
    public static void Plural_selection_follows_the_locale_that_supplied_the_message()
    {
        var source = LocaleFixtures.Source();
        var service = LocaleFixtures.Service(source);

        Assert.Equal("1 coin", service.Resolve(LocaleFixtures.Coins, LocaleFixtures.Args("count", 1)).Text);
        Assert.Equal("0 coins", service.Resolve(LocaleFixtures.Coins, LocaleFixtures.Args("count", 0)).Text);

        service.RequestChange("fr");
        service.Update();

        // CLDR French puts 0 and 1 in the "one" category; English puts only 1 there.
        Assert.Equal("0 pièce", service.Resolve(LocaleFixtures.Coins, LocaleFixtures.Args("count", 0)).Text);
        Assert.Equal("2 pièces", service.Resolve(LocaleFixtures.Coins, LocaleFixtures.Args("count", 2)).Text);
    }

    [Case]
    public static void A_message_that_does_not_parse_in_a_baked_table_resolves_to_the_default_locale_s()
    {
        var source = LocaleFixtures.Source();
        var broken = new System.Collections.Generic.List<StringsEntry> { new("menu.start", "Commencer {$", 1) };
        source.Add(StringTable.Read(StringTableFormat.Write("ui", "fr", broken)));
        source.SetState("fr", LocaleLoadState.Ready);
        var service = LocaleFixtures.Service(source);
        service.RequestChange("fr");
        service.Update();

        Assert.Equal("Start game", service.Resolve(LocaleFixtures.Start).Text);
    }
}

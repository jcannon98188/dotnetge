using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Localisation;
using DotNetGE.Testing.Cases;
using DotNetGE.Text.Layout;

namespace DotNetGE.Text.Rendering.Cases;

/// <summary>Localised references resolve at layout (ADR 0024, AC2 of ticket 34): a locale change shows in the next layout and no stale layout is ever served.</summary>
public static class LocalisedLayoutCases
{
    private static readonly TextStyle Style = TextStyle.Plain(1, 40f);
    private static readonly StringKey Start = new("ui", "menu.start");
    private static readonly StringKey Hint = new("ui", "hint");

    private static (LocaleService Service, MemoryStringTableSource Source) Locales()
    {
        var source = new MemoryStringTableSource();
        source.Add(StringTable.Parse("ui", "en", "menu.start = Start game\nhint = Press {$key} to {#color value=|#ff0000|}jump{/color}\n"));
        source.Add(StringTable.Parse("ui", "fr", "menu.start = Commencer\nhint = Appuyez sur {$key} pour {#color value=|#ff0000|}sauter{/color}\n"));
        var service = new LocaleService(["en", "fr"], "en", source);
        service.Update();
        return (service, source);
    }

    [Case(Name = "localised-layout-re-resolves-after-a-locale-change")]
    public static void A_locale_change_shows_in_the_next_layout_of_the_same_key()
    {
        var fonts = CaseFonts.Load();
        using var world = new World();
        var layouts = new TextLayoutService(world.Text, fonts);
        var (locale, _) = Locales();

        var english = layouts.Layout(locale, Start, null, Style, float.PositiveInfinity);
        var englishPlain = layouts.Layout(world.Text.Create("Start game"), Style, float.PositiveInfinity);
        Assert.Near(englishPlain.Width, english.Width, 1e-3f);
        Assert.Equal(englishPlain.Glyphs.Count, english.Glyphs.Count);

        locale.RequestChange("fr");
        Assert.Equal(LocaleOutcomeKind.LocaleChanged, locale.Update().Kind);

        var french = layouts.Layout(locale, Start, null, Style, float.PositiveInfinity);
        var frenchPlain = layouts.Layout(world.Text.Create("Commencer"), Style, float.PositiveInfinity);
        Assert.Near(frenchPlain.Width, french.Width, 1e-3f);
        Assert.Equal(frenchPlain.Glyphs.Count, french.Glyphs.Count);
        Assert.True(french.Glyphs.Count != english.Glyphs.Count, "the two languages must not lay out alike");
    }

    [Case(Name = "localised-layout-cache-is-reused-and-dropped-on-a-locale-change")]
    public static void The_cache_serves_a_repeated_key_and_never_serves_a_layout_of_the_previous_locale()
    {
        var fonts = CaseFonts.Load();
        using var world = new World();
        var layouts = new TextLayoutService(world.Text, fonts);
        var (locale, _) = Locales();

        var first = layouts.Layout(locale, Start, null, Style, float.PositiveInfinity);
        var second = layouts.Layout(locale, Start, null, Style, float.PositiveInfinity);
        Assert.True(ReferenceEquals(first, second), "the same key in the same locale must be served from the cache");
        Assert.Equal(1, layouts.Hits);
        Assert.Equal(1, layouts.Count);

        locale.RequestChange("fr");
        locale.Update();
        var third = layouts.Layout(locale, Start, null, Style, float.PositiveInfinity);

        Assert.False(ReferenceEquals(first, third), "a layout of the previous locale must not be served");
        Assert.Equal(1, layouts.Count, "the layouts of the previous locale must be dropped");
    }

    [Case(Name = "localised-layout-arguments-and-markup-reach-the-layout")]
    public static void Arguments_change_the_text_and_markup_colours_the_glyphs()
    {
        var fonts = CaseFonts.Load();
        using var world = new World();
        var layouts = new TextLayoutService(world.Text, fonts);
        var (locale, _) = Locales();

        var jump = layouts.Layout(locale, Hint, new Dictionary<string, object?> { ["key"] = "W" }, Style, float.PositiveInfinity);
        var plain = layouts.Layout(world.Text.Create("Press W to jump"), Style, float.PositiveInfinity);
        var other = layouts.Layout(locale, Hint, new Dictionary<string, object?> { ["key"] = "Space" }, Style, float.PositiveInfinity);

        Assert.Equal(plain.Glyphs.Count, jump.Glyphs.Count);
        Assert.True(other.Glyphs.Count > jump.Glyphs.Count, "a longer argument must make a longer text");
        var red = 0;
        foreach (var glyph in jump.Glyphs)
        {
            if (glyph.Color == 0xFF0000FF)
            {
                red++;
            }
        }

        Assert.Equal(4, red, "only the four letters of 'jump' are in the markup's colour");
    }
}

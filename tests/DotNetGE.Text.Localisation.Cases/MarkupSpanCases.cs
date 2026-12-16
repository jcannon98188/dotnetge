using System;
using System.Collections.Generic;
using DotNetGE.Assets;
using DotNetGE.Ecs;
using DotNetGE.Localisation;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Text.Localisation.Cases;

/// <summary>Message markup becomes Text Spans (ADR 0024): the closed attribute set of colour, size multiplier, font stack, weight, italic, underline, strikethrough, language, inline image and link tag.</summary>
public static class MarkupSpanCases
{
    private static readonly StringKey Key = new("m", "k");

    private static TextValue Resolve(string message, out IReadOnlyList<string> problems)
    {
        var source = new MemoryStringTableSource();
        source.Add(StringTable.Parse("m", "en", "k = " + message + "\n"));
        var service = new LocaleService(["en"], "en", source);
        service.Update();
        return service.Resolve(Key, null, out problems);
    }

    [Case]
    public static void Each_attribute_of_the_closed_set_becomes_a_span_over_the_text_it_wraps()
    {
        var value = Resolve("{#color value=|#ff8000|}red{/color} {#size value=1.5}big{/size} {#weight value=bold}bold{/weight} {#italic}i{/italic}{#underline}u{/underline}{#strikethrough}s{/strikethrough}", out var problems);

        Assert.Equal("red big bold ius", value.Text);
        Assert.Equal(0, problems.Count, string.Join("; ", problems));
        Assert.Equal(6, value.Spans.Length);
        Assert.Equal(new TextSpan(0, 3, 0xFF8000FF, 0f, 0, 0), value.Spans[0]);
        Assert.Equal(new TextSpan(4, 3, 0, 0f, 0, 0, TextSpanStyle.None, 1.5f, 0, 0, 0), value.Spans[1]);
        Assert.Equal(new TextSpan(8, 4, 0, 0f, 700, 0), value.Spans[2]);
        Assert.Equal(TextSpanStyle.Italic, value.Spans[3].Style);
        Assert.Equal(13, value.Spans[3].Start);
        Assert.Equal(TextSpanStyle.Underline, value.Spans[4].Style);
        Assert.Equal(TextSpanStyle.Strikethrough, value.Spans[5].Style);
    }

    [Case]
    public static void Language_link_image_and_font_carry_ids_and_stay_plain_data()
    {
        var value = Resolve("{#lang value=ja}日本{/lang} {#link tag=shop}shop{/link} {#image src=|icons/coin.png|}¤{/image} {#font stack=|fonts/ui.fontstack|}f{/font}", out var problems);

        Assert.Equal(0, problems.Count, string.Join("; ", problems));
        Assert.Equal(4, value.Spans.Length);

        // "ja" hashed by an independent FNV-1a 64 implementation.
        Assert.Equal(0x08c16307b564e954UL, value.Spans[0].Language);
        Assert.Equal(TextSpan.TagId("shop"), value.Spans[1].Link);
        Assert.Equal(AssetId.FromPath("icons/coin.png").Value, value.Spans[2].Image);
        Assert.Equal(AssetId.FromPath("fonts/ui.fontstack").Value, value.Spans[3].Font);
    }

    [Case]
    public static void Colour_forms_and_weight_names_are_read_exactly()
    {
        Assert.Equal(0xFF0000FFu, Resolve("{#color value=|#f00|}x{/color}", out _).Spans[0].Color);
        Assert.Equal(0x11223344u, Resolve("{#color value=|#11223344|}x{/color}", out _).Spans[0].Color);
        Assert.Equal(0x336699FFu, Resolve("{#color value=|#369|}x{/color}", out _).Spans[0].Color);
        Assert.Equal((ushort)300, Resolve("{#weight value=light}x{/weight}", out _).Spans[0].Weight);
        Assert.Equal((ushort)650, Resolve("{#weight value=650}x{/weight}", out _).Spans[0].Weight);
    }

    [Case]
    public static void Markup_outside_the_set_or_with_a_bad_option_is_reported_and_leaves_the_text_alone()
    {
        var value = Resolve("{#blink}a{/blink} {#color value=red}b{/color} {#size value=-2}c{/size} {#weight value=2000}d{/weight}", out var problems);

        Assert.Equal("a b c d", value.Text);
        Assert.Equal(0, value.Spans.Length);
        Assert.Equal(4, problems.Count, string.Join("; ", problems));
    }

    [Case]
    public static void Nested_markup_makes_one_span_per_element_and_arguments_move_the_spans()
    {
        var source = new MemoryStringTableSource();
        source.Add(StringTable.Parse("m", "en", "k = {#weight value=bold}Hi {$name}{#italic}!{/italic}{/weight} bye\n"));
        var service = new LocaleService(["en"], "en", source);
        service.Update();

        var value = service.Resolve(Key, new Dictionary<string, object?> { ["name"] = "Alexandra" });

        Assert.Equal("Hi Alexandra! bye", value.Text);
        Assert.Equal(2, value.Spans.Length);
        Assert.Equal(0, value.Spans[0].Start);
        Assert.Equal(13, value.Spans[0].Length);
        Assert.Equal(12, value.Spans[1].Start);
        Assert.Equal(1, value.Spans[1].Length);
    }

    [Case]
    public static void An_empty_span_is_dropped_except_for_an_inline_image()
    {
        var value = Resolve("a{#italic}{/italic}b{#image src=|icons/coin.png|}{/image}c", out _);

        Assert.Equal("abc", value.Text);
        Assert.Equal(1, value.Spans.Length);
        Assert.Equal(AssetId.FromPath("icons/coin.png").Value, value.Spans[0].Image);
        Assert.Equal(2, value.Spans[0].Start);
        Assert.Equal(0, value.Spans[0].Length);
    }
}

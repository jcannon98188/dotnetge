using System;
using System.Collections.Generic;
using System.IO;
using DotNetGE.Localisation;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Text.Localisation.Cases;

/// <summary>String Tables (ADR 0024): the <c>.strings</c> text format, the 64-bit key ids and the baked bytes the baker writes and the runtime reads.</summary>
public static class StringTableCases
{
    [Case]
    public static void A_key_id_is_the_FNV_1a_hash_of_table_colon_key()
    {
        // The literal comes from an independent FNV-1a 64 implementation over the UTF-8 bytes of "ui:menu.start".
        Assert.Equal(0xb577388b614471aeUL, new StringKey("ui", "menu.start").Id);
        Assert.NotEqual(new StringKey("ui", "menu.start").Id, new StringKey("menu", "ui.start").Id);
    }

    [Case]
    public static void A_strings_file_is_read_into_a_table_by_key()
    {
        var table = StringTable.Parse("ui", "en", "# a comment\n\nmenu.start = Start game\r\nscore = Score: {$points :number}\nlines = one\\ntwo\n");

        Assert.Equal(3, table.Count);
        Assert.Equal("ui", table.Table);
        Assert.Equal("en", table.Locale);
        Assert.True(table.TryGetSource(new StringKey("ui", "menu.start"), out var start));
        Assert.Equal("Start game", start);
        Assert.True(table.TryGetSource(new StringKey("ui", "lines"), out var lines));
        Assert.Equal("one\ntwo", lines, "the two characters \\n are a line break in the message");
        Assert.False(table.Contains(new StringKey("ui", "missing")));
    }

    [Case]
    public static void A_strings_file_with_problems_reports_every_one_of_them()
    {
        var exception = Assert.Throws<FormatException>(() => StringTable.Parse("ui", "en", "menu start = A\nok = fine\nok = again\ngreeting = Hello {$\n= nothing\n"));

        foreach (var expected in new[] { "line 1", "line 3", "line 4", "line 5" })
        {
            Assert.True(exception.Message.Contains(expected, StringComparison.Ordinal), "the message should name " + expected + ": " + exception.Message);
        }
    }

    [Case]
    public static void The_baked_form_round_trips_and_does_not_depend_on_the_order_of_the_entries()
    {
        var problems = new List<KeyValuePair<int, string>>();
        var entries = StringsFile.Parse("a = One\nb.c = Two {$x}\nd = Trois\n", problems);
        var reversed = new List<StringsEntry>(entries);
        reversed.Reverse();

        var baked = StringTableFormat.Write("t", "fr", entries);
        var bakedReversed = StringTableFormat.Write("t", "fr", reversed);
        var table = StringTable.Read(baked);

        Assert.Equal(0, problems.Count);
        Assert.SequenceEqual(baked, bakedReversed);
        Assert.Equal("t", table.Table);
        Assert.Equal("fr", table.Locale);
        Assert.Equal(3, table.Count);
        Assert.True(table.TryGetSource(new StringKey("t", "b.c"), out var message));
        Assert.Equal("Two {$x}", message);
    }

    [Case]
    public static void Two_keys_with_the_same_id_cannot_be_baked_together()
    {
        var entry = new StringsEntry("a", "x", 1);

        Assert.Throws<ArgumentException>(() => StringTableFormat.Write("t", "en", [entry, new StringsEntry("a", "y", 2)]));
    }

    [Case]
    public static void Baked_bytes_that_are_damaged_are_refused_with_a_reason()
    {
        var baked = StringTableFormat.Write("t", "en", [new StringsEntry("a", "One", 1)]);

        Assert.Throws<InvalidDataException>(() => StringTable.Read(new byte[] { 1, 2, 3 }));
        Assert.Throws<InvalidDataException>(() => StringTable.Read(baked.AsSpan(0, baked.Length - 2)));
        var wrongVersion = (byte[])baked.Clone();
        wrongVersion[4] = 9;
        Assert.Throws<InvalidDataException>(() => StringTable.Read(wrongVersion));
        var trailing = new byte[baked.Length + 1];
        baked.CopyTo(trailing, 0);
        Assert.Throws<InvalidDataException>(() => StringTable.Read(trailing));
    }
}

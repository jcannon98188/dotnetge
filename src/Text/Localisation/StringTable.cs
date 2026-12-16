using System;
using System.Collections.Generic;
using System.IO;
using DotNetGE.Assets;
using DotNetGE.Text.Localisation;

namespace DotNetGE.Localisation;

/// <summary>
/// One String Table in one locale (ADR 0024): the messages of a <c>table.locale.strings</c> file by <see cref="StringKey"/> id. A message is a MessageFormat 2
/// message; it is parsed the first time it is used and kept. A table belongs to the Game thread.
/// </summary>
[UnstableApi]
public sealed class StringTable
{
    private readonly ulong[] _ids;
    private readonly string[] _messages;
    private readonly Mf2Message?[] _parsed;
    private readonly bool[] _failed;

    private StringTable(string table, string locale, ulong[] ids, string[] messages)
    {
        Table = table;
        Locale = locale;
        _ids = ids;
        _messages = messages;
        _parsed = new Mf2Message?[ids.Length];
        _failed = new bool[ids.Length];
    }

    /// <summary>The name of the table, such as <c>ui</c>.</summary>
    public string Table { get; }

    /// <summary>The locale of the table, such as <c>en</c>.</summary>
    public string Locale { get; }

    /// <summary>The number of messages.</summary>
    public int Count => _ids.Length;

    /// <summary>
    /// Reads the text of a <c>.strings</c> file (<c>key = message</c> per line). Every message is checked, so a table made from source never holds a message that
    /// cannot be formatted; the baker checks the same way, and so the baked form is parsed lazily.
    /// </summary>
    /// <exception cref="FormatException">A line is not an entry, a key is invalid or repeated, or a message is not valid MessageFormat 2; the message lists every problem.</exception>
    public static StringTable Parse(string table, string locale, string text)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(locale);
        ArgumentNullException.ThrowIfNull(text);
        var problems = new List<KeyValuePair<int, string>>();
        var entries = StringsFile.Parse(text, problems);
        foreach (var entry in entries)
        {
            try
            {
                Mf2Message.Parse(entry.Message);
            }
            catch (Mf2Exception exception)
            {
                problems.Add(new KeyValuePair<int, string>(entry.Line, "the message of '" + entry.Key + "' is not valid MessageFormat 2 (" + exception.ErrorType + ": " + exception.Message + ")"));
            }
        }

        if (problems.Count > 0)
        {
            problems.Sort((a, b) => a.Key.CompareTo(b.Key));
            var lines = new List<string>();
            foreach (var problem in problems)
            {
                lines.Add("line " + problem.Key + ": " + problem.Value);
            }

            throw new FormatException("The String Table '" + table + "' (" + locale + ") has problems: " + string.Join("; ", lines));
        }

        StringTableFormat.Read(StringTableFormat.Write(table, locale, entries), out _, out _, out var ids, out var messages);
        return new StringTable(table, locale, ids, messages);
    }

    /// <summary>Reads the baked form of a table (what the <c>strings</c> importer wrote).</summary>
    /// <exception cref="InvalidDataException">The bytes are not a String Table of this version.</exception>
    public static StringTable Read(ReadOnlySpan<byte> baked)
    {
        StringTableFormat.Read(baked.ToArray(), out var table, out var locale, out var ids, out var messages);
        return new StringTable(table, locale, ids, messages);
    }

    /// <summary>True when the table has a message for <paramref name="key"/>. The key's table name is not compared: pick the table first.</summary>
    public bool Contains(StringKey key) => Find(key.Id) >= 0;

    /// <summary>The message source of <paramref name="key"/>, or false when the table has none.</summary>
    public bool TryGetSource(StringKey key, out string message)
    {
        var index = Find(key.Id);
        message = index >= 0 ? _messages[index] : string.Empty;
        return index >= 0;
    }

    /// <summary>The parsed message of a key id; false when the table has none, or the message does not parse (a baked table is only checked at bake time).</summary>
    internal bool TryGetMessage(ulong id, out Mf2Message message)
    {
        var index = Find(id);
        if (index < 0 || _failed[index])
        {
            message = null!;
            return false;
        }

        if (_parsed[index] is not { } parsed)
        {
            try
            {
                parsed = Mf2Message.Parse(_messages[index]);
            }
            catch (Mf2Exception)
            {
                _failed[index] = true;
                message = null!;
                return false;
            }

            _parsed[index] = parsed;
        }

        message = parsed;
        return true;
    }

    private int Find(ulong id)
    {
        var index = Array.BinarySearch(_ids, id);
        return index >= 0 ? index : -1;
    }
}

/// <summary>The loader of <c>strings</c> Assets (ADR 0024, 0017): the baked String Tables the <c>strings</c> importer writes.</summary>
[UnstableApi]
public sealed class StringTableLoader : AssetLoader<StringTable>
{
    /// <inheritdoc />
    public override string Kind => "strings";

    /// <inheritdoc />
    public override StringTable Decode(AssetDecodeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return StringTable.Read(context.Data);
    }
}

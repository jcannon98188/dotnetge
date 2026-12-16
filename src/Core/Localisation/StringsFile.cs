using System.Collections.Generic;

namespace DotNetGE.Localisation;

// This file is also compiled into DotNetGE.Core.Generators, DotNetGE.Content.Build and DotNetGE.Text, so that the build, the baker and the runtime
// read a .strings file the same way. Keep it internal and free of APIs newer than netstandard2.0.

/// <summary>One entry of a <c>.strings</c> file: a dotted key and its MessageFormat 2 message source.</summary>
internal readonly struct StringsEntry
{
    internal StringsEntry(string key, string message, int line)
    {
        Key = key;
        Message = message;
        Line = line;
    }

    /// <summary>The dotted key.</summary>
    internal string Key { get; }

    /// <summary>The message source: a MessageFormat 2 message in the V1 subset.</summary>
    internal string Message { get; }

    /// <summary>The one-based line of the entry, for diagnostics.</summary>
    internal int Line { get; }
}

/// <summary>
/// The text format of a String Table file (ADR 0024): one entry per line as <c>key = message</c>; blank lines and lines that start with <c>#</c> are ignored;
/// the message is the rest of the line after the first <c>=</c>, with surrounding spaces and tabs trimmed. A literal line break in a message is written
/// as the escape <c>\n</c> (MessageFormat 2 itself has no escape for it, so the loader turns the two characters into a line feed in the message text).
/// </summary>
internal static class StringsFile
{
    /// <summary>Reads the entries of <paramref name="text"/>. A line that is not an entry, or an invalid or repeated key, is reported through <paramref name="problems"/> as (line, reason) and skipped.</summary>
    internal static List<StringsEntry> Parse(string text, List<KeyValuePair<int, string>> problems)
    {
        var entries = new List<StringsEntry>();
        var seen = new HashSet<string>();
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index].Trim(' ', '\t');
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var number = index + 1;
            var equals = line.IndexOf('=');
            if (equals <= 0)
            {
                problems.Add(new KeyValuePair<int, string>(number, "expected 'key = message'"));
                continue;
            }

            var key = line.Substring(0, equals).Trim(' ', '\t');
            var message = line.Substring(equals + 1).Trim(' ', '\t');
            var problem = StringIdentity.ValidateKey(key);
            if (problem is not null)
            {
                problems.Add(new KeyValuePair<int, string>(number, problem));
                continue;
            }

            if (!seen.Add(key))
            {
                problems.Add(new KeyValuePair<int, string>(number, "the key '" + key + "' is defined twice in this file"));
                continue;
            }

            entries.Add(new StringsEntry(key, message.Replace("\\n", "\n"), number));
        }

        return entries;
    }
}

using System;
using System.Collections.Generic;
using System.Text;
using DotNetGE.Localisation;
using DotNetGE.Text.Localisation;

namespace DotNetGE.Content.Build;

/// <summary>
/// The importer of <c>strings</c> Assets (ADR 0024): reads a <c>table.locale.strings</c> file, checks that every key is a valid dotted key and that every
/// message is valid MessageFormat 2, and writes the table in the runtime's baked layout, keyed by the 64-bit identity of <c>table:key</c>. The table name and
/// the locale come from the file's path (<c>dialogue/intro.fr.strings</c> is the table <c>dialogue/intro</c> in <c>fr</c>). Every problem in a file is reported
/// together, with its line, so a translator sees all of them in one build.
/// </summary>
public sealed class StringTableImporter : IAssetImporter
{
    /// <inheritdoc />
    public string Kind => "strings";

    /// <inheritdoc />
    /// <remarks>Raise this whenever the baked String Table layout or its validation changes in a way that changes bytes.</remarks>
    public int Version => 1;

    /// <inheritdoc />
    public byte[] Import(ImportContext context)
    {
        if (context is null)
        {
            throw new ArgumentNullException(nameof(context));
        }

        if (!StringIdentity.TrySplitPath(context.Path, out var table, out var locale))
        {
            throw new FormatException("'" + context.Path + "' is not a String Table name: it must read <table>.<locale>.strings, such as ui.en.strings or dialogue/intro.fr.strings.");
        }

        string text;
        try
        {
            text = new UTF8Encoding(false, true).GetString(context.Source);
        }
        catch (ArgumentException)
        {
            throw new FormatException("'" + context.Path + "' is not valid UTF-8.");
        }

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
                problems.Add(new KeyValuePair<int, string>(entry.Line, "the message of '" + entry.Key + "' is not valid MessageFormat 2: " + exception.Message));
            }
        }

        if (problems.Count > 0)
        {
            problems.Sort((a, b) => a.Key.CompareTo(b.Key));
            var report = new StringBuilder("'").Append(context.Path).Append("' has ").Append(problems.Count).Append(problems.Count == 1 ? " problem:" : " problems:");
            foreach (var problem in problems)
            {
                report.Append("\n  line ").Append(problem.Key).Append(": ").Append(problem.Value);
            }

            throw new FormatException(report.ToString());
        }

        return StringTableFormat.Write(table, locale, entries);
    }
}

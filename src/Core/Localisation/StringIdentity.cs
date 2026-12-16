using System;
using System.Text;

namespace DotNetGE.Localisation;

// This file is also compiled into DotNetGE.Core.Generators (the String catalog generator) and DotNetGE.Content.Build (the baker), so that the key id a
// generator names, the one the baker packs and the one the runtime computes come from one function. Keep it internal and free of APIs newer than
// netstandard2.0. The public face is StringKey.

/// <summary>The rules for the table names, locale tags and keys of String Tables and the 64-bit id of a key (ADR 0024).</summary>
internal static class StringIdentity
{
    /// <summary>The extension of a String Table file: <c>ui.en.strings</c> is the table <c>ui</c> in the locale <c>en</c>.</summary>
    internal const string FileExtension = ".strings";

    /// <summary>
    /// The 64-bit FNV-1a hash of the UTF-8 bytes of <c>table:key</c>. A table name never holds a colon (it is a content path), so the pair cannot be
    /// confused with another pair.
    /// </summary>
    internal static ulong Hash(string table, string key)
    {
        if (table is null)
        {
            throw new ArgumentNullException(nameof(table));
        }

        if (key is null)
        {
            throw new ArgumentNullException(nameof(key));
        }

        var hash = 0xcbf29ce484222325UL;
        foreach (var b in Encoding.UTF8.GetBytes(table + ":" + key))
        {
            hash ^= b;
            hash *= 0x100000001b3UL;
        }

        return hash;
    }

    /// <summary>Checks a dotted key (<c>menu.start</c>): segments of letters, digits, <c>_</c> and <c>-</c>, none empty. Returns the reason it is invalid, or null.</summary>
    internal static string? ValidateKey(string key)
    {
        if (key is null)
        {
            throw new ArgumentNullException(nameof(key));
        }

        if (key.Length == 0)
        {
            return "the key is empty";
        }

        var segmentLength = 0;
        foreach (var c in key)
        {
            if (c == '.')
            {
                if (segmentLength == 0)
                {
                    return "the key has an empty segment";
                }

                segmentLength = 0;
                continue;
            }

            if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-'))
            {
                return "the key contains '" + c + "'; a key is dotted segments of letters, digits, '_' and '-'";
            }

            segmentLength++;
        }

        return segmentLength == 0 ? "the key ends with a dot" : null;
    }

    /// <summary>
    /// Splits the content path of a String Table file, <c>ui/menu.en.strings</c>, into the table (<c>ui/menu</c>) and the locale tag (<c>en</c>). False when the name
    /// is not <c>table.locale.strings</c> with a plausible BCP 47 tag.
    /// </summary>
    internal static bool TrySplitPath(string path, out string table, out string locale)
    {
        table = string.Empty;
        locale = string.Empty;
        if (path is null || !path.EndsWith(FileExtension, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var withoutExtension = path.Substring(0, path.Length - FileExtension.Length);
        var dot = withoutExtension.LastIndexOf('.');
        var slash = withoutExtension.LastIndexOf('/');
        if (dot <= slash + 1 || dot == withoutExtension.Length - 1)
        {
            return false;
        }

        var tag = withoutExtension.Substring(dot + 1);
        if (!IsLocaleTag(tag))
        {
            return false;
        }

        table = withoutExtension.Substring(0, dot);
        locale = tag;
        return true;
    }

    /// <summary>True for a BCP 47 language tag of the shapes the V1 locales use: letters and digits in subtags of 1 to 8 characters separated by '-', the first being 2 or 3 letters.</summary>
    internal static bool IsLocaleTag(string tag)
    {
        if (string.IsNullOrEmpty(tag))
        {
            return false;
        }

        var first = true;
        foreach (var subtag in tag.Split('-'))
        {
            if (subtag.Length == 0 || subtag.Length > 8)
            {
                return false;
            }

            foreach (var c in subtag)
            {
                var letter = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
                var digit = c >= '0' && c <= '9';
                if (!(letter || (digit && !first)))
                {
                    return false;
                }
            }

            if (first && (subtag.Length < 2 || subtag.Length > 3))
            {
                return false;
            }

            first = false;
        }

        return true;
    }
}

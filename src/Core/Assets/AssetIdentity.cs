using System;
using System.Text;

namespace DotNetGE.Assets;

// This file is also compiled into DotNetGE.Core.Generators (the catalog generator) and DotNetGE.Content.Build (the baker), so that the Asset Id a
// generator emits, the one the baker packs and the one the runtime computes come from one function. Keep it internal and free of APIs newer than
// netstandard2.0. The public face is AssetPaths.

/// <summary>The rules for the path an Asset Id is derived from (ADR 0017, ADR 0023); see <c>AssetPaths</c>.</summary>
internal static class AssetIdentity
{
    /// <summary>The character that separates a path from a fragment in the text form <c>path#fragment</c>.</summary>
    internal const char FragmentSeparator = '#';

    /// <summary>
    /// Normalises <paramref name="path"/>: backslashes become forward slashes, leading <c>./</c> and <c>/</c> are dropped (the path is rooted at the
    /// content folder) and non-ASCII text is converted to Unicode NFC. Case is preserved. It does not decide validity; see <see cref="Validate"/>.
    /// </summary>
    internal static string Normalize(string path)
    {
        if (path is null)
        {
            throw new ArgumentNullException(nameof(path));
        }

        var text = path.Replace('\\', '/');
        var start = 0;
        while (true)
        {
            if (start < text.Length && text[start] == '/')
            {
                start++;
            }
            else if (start + 1 < text.Length && text[start] == '.' && text[start + 1] == '/')
            {
                start += 2;
            }
            else
            {
                break;
            }
        }

        text = start == 0 ? text : text.Substring(start);
        return IsAscii(text) ? text : text.Normalize(NormalizationForm.FormC);
    }

    /// <summary>
    /// Checks a normalised path against what every V1 platform can store: it returns the reason the path is invalid, or null when it is fine.
    /// The reasons are the ones the build reports, so a rename that breaks a platform is a build error rather than a silent break.
    /// </summary>
    internal static string? Validate(string normalizedPath)
    {
        if (normalizedPath is null)
        {
            throw new ArgumentNullException(nameof(normalizedPath));
        }

        if (normalizedPath.Length == 0)
        {
            return "the path is empty";
        }

        var segments = normalizedPath.Split('/');
        foreach (var segment in segments)
        {
            if (segment.Length == 0)
            {
                return "the path has an empty segment";
            }

            if (segment == "." || segment == "..")
            {
                return "the path has a '.' or '..' segment, so it would leave the content folder";
            }

            var last = segment[segment.Length - 1];
            if (last == '.' || last == ' ')
            {
                return "the segment '" + segment + "' ends with a dot or a space, which Windows cannot store";
            }

            foreach (var c in segment)
            {
                if (c < ' ' || c == '<' || c == '>' || c == ':' || c == '"' || c == '|' || c == '?' || c == '*' || c == FragmentSeparator)
                {
                    return "the segment '" + segment + "' contains '" + (c < ' ' ? "a control character" : c.ToString()) + "', which is not valid on every V1 platform or is reserved";
                }
            }

            if (IsReservedWindowsName(segment))
            {
                return "the segment '" + segment + "' is a reserved device name on Windows";
            }
        }

        return null;
    }

    /// <summary>The 64-bit FNV-1a hash of the UTF-8 bytes of <paramref name="normalizedPath"/>, or of <c>path#fragment</c> when <paramref name="fragment"/> is given.</summary>
    internal static ulong Hash(string normalizedPath, string? fragment = null)
    {
        if (normalizedPath is null)
        {
            throw new ArgumentNullException(nameof(normalizedPath));
        }

        var text = fragment is null ? normalizedPath : normalizedPath + FragmentSeparator + Normalize(fragment);
        var hash = 0xcbf29ce484222325UL;
        foreach (var b in Encoding.UTF8.GetBytes(text))
        {
            hash ^= b;
            hash *= 0x100000001b3UL;
        }

        return hash;
    }

    private static bool IsAscii(string text)
    {
        foreach (var c in text)
        {
            if (c > 0x7f)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsReservedWindowsName(string segment)
    {
        var dot = segment.IndexOf('.');
        var stem = (dot < 0 ? segment : segment.Substring(0, dot)).ToUpperInvariant();
        switch (stem)
        {
            case "CON":
            case "PRN":
            case "AUX":
            case "NUL":
                return true;
        }

        return stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) && stem[3] >= '1' && stem[3] <= '9';
    }
}

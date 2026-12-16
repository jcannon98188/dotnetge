using System;
using System.Collections.Generic;
using System.Text;
using DotNetGE.Text.Unicode;

namespace DotNetGE.Text.Localisation;

/// <summary>
/// Unicode canonical composition (NFC) over the engine's own pinned Unicode data (ADR 0015), because <c>string.Normalize</c> depends on the host's globalisation
/// libraries and is a no-op in invariant mode on some of the V1 hosts. MessageFormat 2 compares literals and keys after NFC.
/// </summary>
internal static class Nfc
{
    /// <summary>The NFC form of <paramref name="text"/>; ASCII-only text is returned as it is.</summary>
    public static string Normalize(string text)
    {
        var ascii = true;
        foreach (var c in text)
        {
            if (c > 0x7f)
            {
                ascii = false;
                break;
            }
        }

        if (ascii)
        {
            return text;
        }

        var points = new List<uint>(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                points.Add((uint)char.ConvertToUtf32(c, text[i + 1]));
                i++;
            }
            else
            {
                points.Add(c);
            }
        }

        var decomposed = new List<uint>(points.Count + 4);
        foreach (var point in points)
        {
            DecomposeFully(point, decomposed);
        }

        // Canonical ordering: stable sort of each run of non-starters by combining class.
        for (var i = 1; i < decomposed.Count; i++)
        {
            var cc = UnicodeProperties.GetCombiningClass(decomposed[i]);
            if (cc == 0)
            {
                continue;
            }

            var j = i;
            while (j > 0 && UnicodeProperties.GetCombiningClass(decomposed[j - 1]) > cc)
            {
                (decomposed[j - 1], decomposed[j]) = (decomposed[j], decomposed[j - 1]);
                j--;
            }
        }

        var result = new List<uint>(decomposed.Count);
        var starter = -1;
        var lastClass = -1;
        foreach (var point in decomposed)
        {
            var cc = UnicodeProperties.GetCombiningClass(point);
            if (starter >= 0 && (result.Count - 1 == starter || lastClass < cc) && UnicodeProperties.Compose(result[starter], point, out var composed))
            {
                result[starter] = composed;
                continue;
            }

            if (cc == 0)
            {
                starter = result.Count;
            }

            lastClass = cc;
            result.Add(point);
        }

        var builder = new StringBuilder(text.Length);
        foreach (var point in result)
        {
            builder.Append(char.ConvertFromUtf32((int)point));
        }

        return builder.ToString();
    }

    private static void DecomposeFully(uint point, List<uint> output)
    {
        if (UnicodeProperties.Decompose(point, out var a, out var b))
        {
            DecomposeFully(a, output);
            if (b != 0)
            {
                DecomposeFully(b, output);
            }
        }
        else
        {
            output.Add(point);
        }
    }
}

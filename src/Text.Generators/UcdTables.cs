using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DotNetGE.Text.Generators;

/// <summary>
/// Turns the pinned Unicode Character Database files into the C# source of <c>DotNetGE.Text.Unicode.UnicodeData</c> (ADR 0015): one packed
/// 31-bit property word per code point behind a two-stage lookup, plus the bidi bracket pair list. A pure function of the file texts, so the
/// result is identical on every machine and on CoreCLR and Mono alike.
/// </summary>
internal static class UcdTables
{
    /// <summary>The Unicode version the engine is pinned to. Every UCD file must be this version.</summary>
    public const string UnicodeVersion = "17.0.0";

    public const int CodePointCount = 0x110000;

    private const int BlockShift = 6;

    private const int BlockSize = 1 << BlockShift;

    public static readonly string[] RequiredFiles =
    [
        "UnicodeData.txt",
        "LineBreak.txt",
        "EastAsianWidth.txt",
        "BidiBrackets.txt",
        "DerivedBidiClass.txt",
        "GraphemeBreakProperty.txt",
        "WordBreakProperty.txt",
        "emoji-data.txt",
        "DerivedCoreProperties.txt",
    ];

    // The order of each list is the numeric value of the enum member, and the packed-word layout below depends on the bit widths.
    internal static readonly string[] BidiClasses =
        ["L", "R", "AL", "EN", "ES", "ET", "AN", "CS", "NSM", "BN", "B", "S", "WS", "ON", "LRE", "LRO", "RLE", "RLO", "PDF", "LRI", "RLI", "FSI", "PDI"];

    private static readonly Dictionary<string, string> BidiLongNames = new(StringComparer.Ordinal)
    {
        ["Left_To_Right"] = "L",
        ["Right_To_Left"] = "R",
        ["Arabic_Letter"] = "AL",
        ["European_Number"] = "EN",
        ["European_Separator"] = "ES",
        ["European_Terminator"] = "ET",
        ["Arabic_Number"] = "AN",
        ["Common_Separator"] = "CS",
        ["Nonspacing_Mark"] = "NSM",
        ["Boundary_Neutral"] = "BN",
        ["Paragraph_Separator"] = "B",
        ["Segment_Separator"] = "S",
        ["White_Space"] = "WS",
        ["Other_Neutral"] = "ON",
        ["Left_To_Right_Embedding"] = "LRE",
        ["Left_To_Right_Override"] = "LRO",
        ["Right_To_Left_Embedding"] = "RLE",
        ["Right_To_Left_Override"] = "RLO",
        ["Pop_Directional_Format"] = "PDF",
        ["Left_To_Right_Isolate"] = "LRI",
        ["Right_To_Left_Isolate"] = "RLI",
        ["First_Strong_Isolate"] = "FSI",
        ["Pop_Directional_Isolate"] = "PDI",
    };

    internal static readonly string[] BracketTypes = ["None", "Open", "Close"];

    internal static readonly string[] LineBreakClasses =
    [
        "BK", "CM", "CR", "GL", "LF", "NL", "SP", "WJ", "ZW", "ZWJ", "AI", "AK", "AL", "AP", "AS", "B2", "BA", "BB", "CB", "CJ", "CL", "CP", "EB", "EM", "EX",
        "H2", "H3", "HH", "HL", "HY", "ID", "IN", "IS", "JL", "JT", "JV", "NS", "NU", "OP", "PO", "PR", "QU", "RI", "SA", "SG", "SY", "VF", "VI", "XX",
    ];

    internal static readonly string[] GraphemeBreakClasses =
        ["Other", "CR", "LF", "Control", "Extend", "ZWJ", "RegionalIndicator", "Prepend", "SpacingMark", "L", "V", "T", "LV", "LVT"];

    internal static readonly string[] WordBreakClasses =
    [
        "Other", "CR", "LF", "Newline", "Extend", "ZWJ", "RegionalIndicator", "Format", "Katakana", "HebrewLetter", "ALetter", "SingleQuote", "DoubleQuote",
        "MidNumLet", "MidLetter", "MidNum", "Numeric", "ExtendNumLet", "WSegSpace",
    ];

    internal static readonly string[] IndicConjunctBreaks = ["None", "Linker", "Consonant", "Extend"];

    internal static readonly string[] GeneralCategories =
    [
        "Lu", "Ll", "Lt", "Lm", "Lo", "Mn", "Mc", "Me", "Nd", "Nl", "No", "Pc", "Pd", "Ps", "Pe", "Pi", "Pf", "Po", "Sm", "Sc", "Sk", "So",
        "Zs", "Zl", "Zp", "Cc", "Cf", "Cs", "Co", "Cn",
    ];

    // Bit layout of the packed word: shift and width of each field. They must add up to at most 32.
    private const int BidiShift = 0;
    private const int BidiBits = 5;
    private const int BracketShift = 5;
    private const int BracketBits = 2;
    private const int LineBreakShift = 7;
    private const int LineBreakBits = 6;
    private const int GraphemeShift = 13;
    private const int GraphemeBits = 4;
    private const int WordShift = 17;
    private const int WordBits = 5;
    private const int ExtPictShift = 22;
    private const int ConjunctShift = 23;
    private const int ConjunctBits = 2;
    private const int WideShift = 25;
    private const int CategoryShift = 26;
    private const int CategoryBits = 5;

    /// <summary>Builds the source, or returns null and fills <paramref name="errors"/>.</summary>
    public static string? Generate(IReadOnlyDictionary<string, string> files, List<string> errors)
    {
        foreach (var name in RequiredFiles)
        {
            if (!files.ContainsKey(name))
            {
                errors.Add($"The Unicode data file {name} is missing from the AdditionalFiles of the text project.");
            }
        }

        if (errors.Count > 0)
        {
            return null;
        }

        foreach (var pair in files)
        {
            // UnicodeData.txt carries no header, so its version is pinned by the hash recorded in src/Text/Unicode/README.md instead.
            if (pair.Key != "UnicodeData.txt")
            {
                CheckVersion(pair.Key, pair.Value, errors);
            }
        }

        if (errors.Count > 0)
        {
            return null;
        }

        var words = new uint[CodePointCount];

        var bidi = new int[CodePointCount];
        Fill(bidi, -1);
        ApplyBidiClasses(files["DerivedBidiClass.txt"], bidi, errors);

        var lineBreak = new int[CodePointCount];
        Fill(lineBreak, Array.IndexOf(LineBreakClasses, "XX"));
        ApplyProperty("LineBreak.txt", files["LineBreak.txt"], lineBreak, LineBreakClasses, null, errors);

        var grapheme = new int[CodePointCount];
        ApplyProperty("GraphemeBreakProperty.txt", files["GraphemeBreakProperty.txt"], grapheme, GraphemeBreakClasses, static v => v.Replace("_", string.Empty), errors);

        var word = new int[CodePointCount];
        ApplyProperty("WordBreakProperty.txt", files["WordBreakProperty.txt"], word, WordBreakClasses, static v => v.Replace("_", string.Empty), errors);

        var wide = new int[CodePointCount];
        ApplyProperty("EastAsianWidth.txt", files["EastAsianWidth.txt"], wide, ["N", "Na", "A", "W", "F", "H"], null, errors);

        var extPict = new int[CodePointCount];
        ApplyBooleanProperty(files["emoji-data.txt"], "Extended_Pictographic", extPict);

        var conjunct = new int[CodePointCount];
        ApplyInCb(files["DerivedCoreProperties.txt"], conjunct, errors);

        var category = new int[CodePointCount];
        var canonicalSingletons = new Dictionary<int, int>();
        ApplyUnicodeData(files["UnicodeData.txt"], category, canonicalSingletons, errors);

        var brackets = ParseBrackets(files["BidiBrackets.txt"], canonicalSingletons, errors);

        if (errors.Count > 0)
        {
            return null;
        }

        var bracketType = new int[CodePointCount];
        foreach (var bracket in brackets)
        {
            bracketType[bracket.CodePoint] = bracket.IsOpen ? 1 : 2;
        }

        for (var cp = 0; cp < CodePointCount; cp++)
        {
            var wideBit = wide[cp] >= 3 ? 1 : 0; // W, F or H (the values after A in the list above)
            words[cp] =
                ((uint)bidi[cp] << BidiShift)
                | ((uint)bracketType[cp] << BracketShift)
                | ((uint)lineBreak[cp] << LineBreakShift)
                | ((uint)grapheme[cp] << GraphemeShift)
                | ((uint)word[cp] << WordShift)
                | ((uint)extPict[cp] << ExtPictShift)
                | ((uint)conjunct[cp] << ConjunctShift)
                | ((uint)wideBit << WideShift)
                | ((uint)category[cp] << CategoryShift);
        }

        return Emit(words, brackets);
    }

    private static void CheckVersion(string name, string text, List<string> errors)
    {
        if (name == "emoji-data.txt")
        {
            // Emoji data is versioned as "# Version: 17.0" (the emoji version tracks the Unicode version without the update number).
            var emojiVersion = Regex.Match(text, @"^#\s*Version:\s*(\d+\.\d+)", RegexOptions.Multiline);
            if (!emojiVersion.Success || emojiVersion.Groups[1].Value != UnicodeVersion.Substring(0, UnicodeVersion.LastIndexOf('.')))
            {
                errors.Add($"{name} is not Unicode {UnicodeVersion}.");
            }

            return;
        }

        var first = text.Length == 0 ? string.Empty : text.Substring(0, Math.Min(text.Length, 200));
        var match = Regex.Match(first, @"^#\s*\S+-(\d+\.\d+\.\d+)\.txt");
        if (!match.Success || match.Groups[1].Value != UnicodeVersion)
        {
            errors.Add($"{name} is not Unicode {UnicodeVersion}: its first line is '{first.Split('\n')[0].Trim()}'.");
        }
    }

    private static void Fill(int[] values, int value)
    {
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = value;
        }
    }

    /// <summary>One entry of <c>BidiBrackets.txt</c>, with the canonical-equivalence folding of rule BD16 applied.</summary>
    private sealed class Bracket
    {
        public Bracket(int codePoint, int pair, bool isOpen, int canonical)
        {
            CodePoint = codePoint;
            Pair = pair;
            IsOpen = isOpen;
            Canonical = canonical;
        }

        public int CodePoint { get; }

        /// <summary>The canonical form of the matching bracket.</summary>
        public int Pair { get; }

        public bool IsOpen { get; }

        /// <summary>The canonical form of this bracket itself.</summary>
        public int Canonical { get; }
    }

    private static IEnumerable<(string Line, int Number)> DataLines(string text)
    {
        var number = 0;
        foreach (var raw in text.Split('\n'))
        {
            number++;
            var hash = raw.IndexOf('#');
            var data = (hash >= 0 ? raw.Substring(0, hash) : raw).Trim();
            if (data.Length > 0)
            {
                yield return (data, number);
            }
        }
    }

    private static bool TryRange(string field, out int first, out int last)
    {
        field = field.Trim();
        var dots = field.IndexOf("..", StringComparison.Ordinal);
        if (dots < 0)
        {
            var ok = int.TryParse(field, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out first);
            last = first;
            return ok && first < CodePointCount;
        }

        var a = int.TryParse(field.Substring(0, dots), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out first);
        var b = int.TryParse(field.Substring(dots + 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out last);
        return a && b && last < CodePointCount && first <= last;
    }

    private static void ApplyBidiClasses(string text, int[] values, List<string> errors)
    {
        // The @missing lines give the defaults of unassigned code points (RTL blocks, currency symbols) and come before the data lines.
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("# @missing:", StringComparison.Ordinal))
            {
                var fields = line.Substring("# @missing:".Length).Split(';');
                if (fields.Length == 2 && TryRange(fields[0], out var first, out var last) && ResolveBidi(fields[1].Trim()) is var index and >= 0)
                {
                    SetRange(values, first, last, index);
                }
                else
                {
                    errors.Add("DerivedBidiClass.txt has an unreadable @missing line: " + line);
                }

                continue;
            }

            var hash = line.IndexOf('#');
            var data = (hash >= 0 ? line.Substring(0, hash) : line).Trim();
            if (data.Length == 0)
            {
                continue;
            }

            var parts = data.Split(';');
            if (parts.Length < 2 || !TryRange(parts[0], out var f, out var l) || ResolveBidi(parts[1].Trim()) is var value and < 0)
            {
                errors.Add("DerivedBidiClass.txt has an unreadable line: " + line);
                continue;
            }

            SetRange(values, f, l, ResolveBidi(parts[1].Trim()));
        }

        for (var cp = 0; cp < values.Length; cp++)
        {
            if (values[cp] < 0)
            {
                values[cp] = 0; // L: "All code points not explicitly listed for Bidi_Class have the value Left_To_Right"
            }
        }
    }

    private static int ResolveBidi(string name)
    {
        if (BidiLongNames.TryGetValue(name, out var shortName))
        {
            name = shortName;
        }

        return Array.IndexOf(BidiClasses, name);
    }

    private static void ApplyProperty(string file, string text, int[] values, string[] names, Func<string, string>? normalize, List<string> errors)
    {
        foreach (var (line, number) in DataLines(text))
        {
            var parts = line.Split(';');
            if (parts.Length < 2 || !TryRange(parts[0], out var first, out var last))
            {
                errors.Add($"{file} line {number} is unreadable: {line}");
                continue;
            }

            var name = parts[1].Trim();
            if (normalize != null)
            {
                name = normalize(name);
            }

            var index = Array.IndexOf(names, name);
            if (index < 0)
            {
                errors.Add($"{file} line {number} names the unknown value '{name}'. Add it to the value list in UcdTables.cs and to the packed-word layout if it needs more bits.");
                continue;
            }

            SetRange(values, first, last, index);
        }
    }

    private static void ApplyBooleanProperty(string text, string property, int[] values)
    {
        foreach (var (line, _) in DataLines(text))
        {
            var parts = line.Split(';');
            if (parts.Length >= 2 && parts[1].Trim() == property && TryRange(parts[0], out var first, out var last))
            {
                SetRange(values, first, last, 1);
            }
        }
    }

    private static void ApplyInCb(string text, int[] values, List<string> errors)
    {
        foreach (var (line, number) in DataLines(text))
        {
            var parts = line.Split(';');
            if (parts.Length < 3 || parts[1].Trim() != "InCB")
            {
                continue;
            }

            var index = Array.IndexOf(IndicConjunctBreaks, parts[2].Trim());
            if (!TryRange(parts[0], out var first, out var last) || index < 0)
            {
                errors.Add($"DerivedCoreProperties.txt line {number} has an unreadable InCB entry: {line}");
                continue;
            }

            SetRange(values, first, last, index);
        }
    }

    private static void ApplyUnicodeData(string text, int[] categories, Dictionary<int, int> canonicalSingletons, List<string> errors)
    {
        var unassigned = Array.IndexOf(GeneralCategories, "Cn");
        Fill(categories, unassigned);
        var rangeStart = -1;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0)
            {
                continue;
            }

            var fields = line.Split(';');
            if (fields.Length < 6 || !int.TryParse(fields[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var cp) || cp >= CodePointCount)
            {
                errors.Add("UnicodeData.txt has an unreadable line: " + line);
                continue;
            }

            var category = Array.IndexOf(GeneralCategories, fields[2]);
            if (category < 0)
            {
                errors.Add($"UnicodeData.txt names the unknown general category '{fields[2]}' at {fields[0]}.");
                continue;
            }

            if (fields[1].EndsWith(", First>", StringComparison.Ordinal))
            {
                rangeStart = cp;
                continue;
            }

            if (fields[1].EndsWith(", Last>", StringComparison.Ordinal) && rangeStart >= 0)
            {
                SetRange(categories, rangeStart, cp, category);
                rangeStart = -1;
                continue;
            }

            categories[cp] = category;
            var decomposition = fields[5];
            if (decomposition.Length > 0 && decomposition[0] != '<' && decomposition.IndexOf(' ') < 0
                && int.TryParse(decomposition, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var target))
            {
                canonicalSingletons[cp] = target;
            }
        }
    }

    private static List<Bracket> ParseBrackets(string text, Dictionary<int, int> canonicalSingletons, List<string> errors)
    {
        var brackets = new List<Bracket>();
        foreach (var (line, number) in DataLines(text))
        {
            var parts = line.Split(';');
            if (parts.Length < 3
                || !int.TryParse(parts[0].Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var cp)
                || !int.TryParse(parts[1].Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var pair)
                || (parts[2].Trim() != "o" && parts[2].Trim() != "c"))
            {
                errors.Add($"BidiBrackets.txt line {number} is unreadable: {line}");
                continue;
            }

            brackets.Add(new Bracket(cp, Canonical(pair, canonicalSingletons), parts[2].Trim() == "o", Canonical(cp, canonicalSingletons)));
        }

        brackets.Sort(static (a, b) => a.CodePoint.CompareTo(b.CodePoint));
        return brackets;
    }

    private static int Canonical(int codePoint, Dictionary<int, int> singletons) =>
        singletons.TryGetValue(codePoint, out var target) ? target : codePoint;

    private static void SetRange(int[] values, int first, int last, int value)
    {
        for (var cp = first; cp <= last; cp++)
        {
            values[cp] = value;
        }
    }

    private static string Emit(uint[] words, List<Bracket> brackets)
    {
        // Two-stage table: stage 1 maps a block of 64 code points to a block number, stage 2 holds each distinct block as indexes into the
        // distinct packed words. Blocks and words are numbered in order of first use, so the output is deterministic.
        var wordIndex = new Dictionary<uint, int>();
        var distinct = new List<uint>();
        var indexes = new int[CodePointCount];
        for (var cp = 0; cp < CodePointCount; cp++)
        {
            if (!wordIndex.TryGetValue(words[cp], out var index))
            {
                index = distinct.Count;
                wordIndex[words[cp]] = index;
                distinct.Add(words[cp]);
            }

            indexes[cp] = index;
        }

        var blockNumbers = new Dictionary<string, int>(StringComparer.Ordinal);
        var stage1 = new List<int>();
        var stage2 = new List<int>();
        var key = new StringBuilder();
        for (var block = 0; block < CodePointCount / BlockSize; block++)
        {
            key.Clear();
            for (var i = 0; i < BlockSize; i++)
            {
                key.Append((char)indexes[(block * BlockSize) + i]);
            }

            var text = key.ToString();
            if (!blockNumbers.TryGetValue(text, out var number))
            {
                number = blockNumbers.Count;
                blockNumbers[text] = number;
                for (var i = 0; i < BlockSize; i++)
                {
                    stage2.Add(indexes[(block * BlockSize) + i]);
                }
            }

            stage1.Add(number);
        }

        var source = new StringBuilder();
        source.Append("// <auto-generated>\n");
        source.Append("// Generated by DotNetGE.Text.Generators from the pinned Unicode ").Append(UnicodeVersion).Append(" data files in src/Text/Unicode/ucd. Do not edit.\n");
        source.Append("// </auto-generated>\n");
        source.Append("#nullable enable\n\nnamespace DotNetGE.Text.Unicode\n{\n");
        EmitEnum(source, "BidiClass", BidiClasses, "public", "The Bidi_Class property (UAX #9, table 4).");
        EmitEnum(source, "BracketType", BracketTypes, "internal", "The Bidi_Paired_Bracket_Type property.");
        EmitEnum(source, "LineBreakClass", LineBreakClasses, "internal", "The Line_Break property (UAX #14).");
        EmitEnum(source, "GraphemeClusterBreak", GraphemeBreakClasses, "internal", "The Grapheme_Cluster_Break property (UAX #29).");
        EmitEnum(source, "WordBreakClass", WordBreakClasses, "internal", "The Word_Break property (UAX #29).");
        EmitEnum(source, "IndicConjunctBreak", IndicConjunctBreaks, "internal", "The Indic_Conjunct_Break property (UAX #44).");
        EmitEnum(source, "GeneralCategory", GeneralCategories, "internal", "The General_Category property.");

        source.Append("    internal static class UnicodeData\n    {\n");
        source.Append("        public const string Version = \"").Append(UnicodeVersion).Append("\";\n\n");
        source.Append("        private const int BlockShift = ").Append(BlockShift.ToString(CultureInfo.InvariantCulture)).Append(";\n");
        source.Append("        private const int BlockMask = ").Append((BlockSize - 1).ToString(CultureInfo.InvariantCulture)).Append(";\n\n");
        source.Append("        /// <summary>The packed property word of a code point; the accessors below unpack it.</summary>\n");
        source.Append("        public static uint Properties(int codePoint) =>\n");
        source.Append("            (uint)codePoint > 0x10FFFF ? Words[0] : Words[Stage2[(Stage1[codePoint >> BlockShift] << BlockShift) | (codePoint & BlockMask)]];\n\n");
        Accessor(source, "BidiClass", "BidiClass", BidiShift, BidiBits);
        Accessor(source, "BracketType", "BracketType", BracketShift, BracketBits);
        Accessor(source, "LineBreakClass", "LineBreakClass", LineBreakShift, LineBreakBits);
        Accessor(source, "GraphemeClusterBreak", "GraphemeClusterBreak", GraphemeShift, GraphemeBits);
        Accessor(source, "WordBreakClass", "WordBreakClass", WordShift, WordBits);
        Accessor(source, "IndicConjunctBreak", "IndicConjunctBreak", ConjunctShift, ConjunctBits);
        Accessor(source, "GeneralCategory", "GeneralCategory", CategoryShift, CategoryBits);
        source.Append("        public static bool IsExtendedPictographic(int codePoint) => ((Properties(codePoint) >> ").Append(ExtPictShift.ToString(CultureInfo.InvariantCulture)).Append(") & 1) != 0;\n\n");
        source.Append("        /// <summary>East_Asian_Width is F, W or H.</summary>\n");
        source.Append("        public static bool IsEastAsianFullWideOrHalf(int codePoint) => ((Properties(codePoint) >> ").Append(WideShift.ToString(CultureInfo.InvariantCulture)).Append(") & 1) != 0;\n\n");

        source.Append("        /// <summary>Finds a paired bracket (BD14 to BD16): its canonical form and the canonical form of its partner.</summary>\n");
        source.Append("        public static bool TryGetBracket(int codePoint, out int canonical, out int pair)\n        {\n");
        source.Append("            var lo = 0;\n            var hi = BracketCodePoints.Length - 1;\n");
        source.Append("            while (lo <= hi)\n            {\n");
        source.Append("                var mid = (lo + hi) >> 1;\n                var candidate = BracketCodePoints[mid];\n");
        source.Append("                if (candidate == codePoint)\n                {\n                    canonical = BracketCanonical[mid];\n                    pair = BracketPairs[mid];\n                    return true;\n                }\n\n");
        source.Append("                if (candidate < codePoint)\n                {\n                    lo = mid + 1;\n                }\n                else\n                {\n                    hi = mid - 1;\n                }\n            }\n\n");
        source.Append("            canonical = codePoint;\n            pair = codePoint;\n            return false;\n        }\n\n");

        EmitArray(source, "ushort", "Stage1", stage1);
        EmitArray(source, "ushort", "Stage2", stage2);
        EmitArray(source, "uint", "Words", distinct);
        EmitArray(source, "int", "BracketCodePoints", brackets.ConvertAll(static b => b.CodePoint));
        EmitArray(source, "int", "BracketCanonical", brackets.ConvertAll(static b => b.Canonical));
        EmitArray(source, "int", "BracketPairs", brackets.ConvertAll(static b => b.Pair));
        source.Append("    }\n}\n");
        return source.ToString();
    }

    private static void EmitEnum(StringBuilder source, string name, string[] members, string accessibility, string summary)
    {
        source.Append("    /// <summary>").Append(summary).Append("</summary>\n");
        source.Append("    ").Append(accessibility).Append(" enum ").Append(name).Append(" : byte\n    {\n");
        for (var i = 0; i < members.Length; i++)
        {
            source.Append("        ").Append(members[i]).Append(" = ").Append(i.ToString(CultureInfo.InvariantCulture)).Append(",\n");
        }

        source.Append("    }\n\n");
    }

    private static void Accessor(StringBuilder source, string method, string type, int shift, int bits)
    {
        source.Append("        public static ").Append(type).Append(" Get").Append(method).Append("(int codePoint) => (").Append(type).Append(")((Properties(codePoint) >> ")
            .Append(shift.ToString(CultureInfo.InvariantCulture)).Append(") & ").Append(((1 << bits) - 1).ToString(CultureInfo.InvariantCulture)).Append(");\n\n");
    }

    private static void EmitArray<T>(StringBuilder source, string type, string name, List<T> values)
    {
        source.Append("        private static global::System.ReadOnlySpan<").Append(type).Append("> ").Append(name).Append(" => new ").Append(type).Append("[]\n        {");
        for (var i = 0; i < values.Count; i++)
        {
            source.Append(i % 16 == 0 ? "\n            " : " ");
            source.Append(Convert.ToString(values[i], CultureInfo.InvariantCulture)).Append(',');
        }

        source.Append("\n        };\n\n");
    }
}

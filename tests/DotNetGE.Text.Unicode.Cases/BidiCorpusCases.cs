using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Text.Unicode.Cases;

/// <summary>
/// The exact-pass gates of ADR 0026 for the Unicode Bidirectional Algorithm: every line of <c>BidiTest.txt</c> (bidirectional classes)
/// and <c>BidiCharacterTest.txt</c> (code points, with brackets) must give the resolved levels and the visual order the file lists, for
/// each paragraph direction the line asks for.
/// </summary>
public static class BidiCorpusCases
{
    private const int MaxFailuresShown = 10;

    private static readonly Dictionary<string, BidiClass> ClassByName = new()
    {
        ["L"] = BidiClass.L, ["R"] = BidiClass.R, ["AL"] = BidiClass.AL, ["EN"] = BidiClass.EN, ["ES"] = BidiClass.ES,
        ["ET"] = BidiClass.ET, ["AN"] = BidiClass.AN, ["CS"] = BidiClass.CS, ["NSM"] = BidiClass.NSM, ["BN"] = BidiClass.BN,
        ["B"] = BidiClass.B, ["S"] = BidiClass.S, ["WS"] = BidiClass.WS, ["ON"] = BidiClass.ON, ["LRE"] = BidiClass.LRE,
        ["LRO"] = BidiClass.LRO, ["RLE"] = BidiClass.RLE, ["RLO"] = BidiClass.RLO, ["PDF"] = BidiClass.PDF, ["LRI"] = BidiClass.LRI,
        ["RLI"] = BidiClass.RLI, ["FSI"] = BidiClass.FSI, ["PDI"] = BidiClass.PDI,
    };

    [Case]
    public static void BidiTest_passes_exactly()
    {
        var failures = new List<string>();
        var checks = 0;
        var expectedLevels = Array.Empty<int>();
        var expectedOrder = Array.Empty<int>();
        var number = 0;
        foreach (var raw in Corpus.Lines("BidiTest.txt"))
        {
            number++;
            var hash = raw.IndexOf('#', StringComparison.Ordinal);
            var line = (hash >= 0 ? raw[..hash] : raw).Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith("@Levels:", StringComparison.Ordinal))
            {
                expectedLevels = ParseLevels(line["@Levels:".Length..]);
                continue;
            }

            if (line.StartsWith("@Reorder:", StringComparison.Ordinal))
            {
                expectedOrder = ParseLevels(line["@Reorder:".Length..]);
                continue;
            }

            if (line[0] == '@')
            {
                continue;
            }

            var semicolon = line.IndexOf(';', StringComparison.Ordinal);
            var names = line[..semicolon].Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            var classes = new BidiClass[names.Length];
            for (var i = 0; i < names.Length; i++)
            {
                classes[i] = ClassByName[names[i]];
            }

            var bitset = int.Parse(line[(semicolon + 1)..].Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            foreach (var (bit, direction) in Directions)
            {
                if ((bitset & bit) == 0)
                {
                    continue;
                }

                checks++;
                var paragraph = BidiParagraph.Create(classes, direction);
                var problem = Compare(paragraph, null, expectedLevels, expectedOrder);
                if (problem is not null)
                {
                    AddFailure(failures, $"BidiTest.txt line {number} ({direction}): {line}: {problem}");
                }
            }
        }

        Finish("BidiTest.txt", checks, failures);
    }

    [Case]
    public static void BidiCharacterTest_passes_exactly()
    {
        var failures = new List<string>();
        var checks = 0;
        var number = 0;
        foreach (var raw in Corpus.Lines("BidiCharacterTest.txt"))
        {
            number++;
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var fields = line.Split(';');
            var text = new StringBuilder();
            var unitToCodePoint = new List<int>();
            var codePointCount = 0;
            foreach (var token in fields[0].Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
            {
                var piece = char.ConvertFromUtf32(int.Parse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                text.Append(piece);
                for (var i = 0; i < piece.Length; i++)
                {
                    unitToCodePoint.Add(codePointCount);
                }

                codePointCount++;
            }

            var direction = fields[1].Trim() switch
            {
                "0" => BidiDirection.LeftToRight,
                "1" => BidiDirection.RightToLeft,
                _ => BidiDirection.Auto,
            };
            var expectedParagraphLevel = int.Parse(fields[2].Trim(), CultureInfo.InvariantCulture);
            checks++;
            var paragraph = BidiParagraph.Create(text.ToString(), direction);
            var problem = paragraph.ParagraphLevel != expectedParagraphLevel
                ? $"paragraph level {paragraph.ParagraphLevel}, expected {expectedParagraphLevel}"
                : Compare(paragraph, unitToCodePoint, ParseLevels(fields[3]), ParseLevels(fields[4]));
            if (problem is not null)
            {
                AddFailure(failures, $"BidiCharacterTest.txt line {number}: {line}: {problem}");
            }
        }

        Finish("BidiCharacterTest.txt", checks, failures);
    }

    [Case]
    public static void Trailing_whitespace_takes_the_paragraph_level_only_at_line_ends()
    {
        // Rule L1 on Hebrew alef, space, Hebrew bet in a left-to-right paragraph: the space sits between two right-to-left letters, so on one
        // line it is level 1 with them; cut the line after the space and the space is trailing whitespace, reset to the paragraph level 0.
        var paragraph = BidiParagraph.Create("א ב", BidiDirection.LeftToRight);
        Assert.Equal(0, paragraph.ParagraphLevel);

        var whole = new byte[3];
        paragraph.GetLineLevels(0, 3, whole);
        Assert.SequenceEqual(new byte[] { 1, 1, 1 }, whole);

        var cut = new byte[2];
        paragraph.GetLineLevels(0, 2, cut);
        Assert.SequenceEqual(new byte[] { 1, 0 }, cut);
    }

    private static readonly (int Bit, BidiDirection Direction)[] Directions =
    [
        (1, BidiDirection.Auto),
        (2, BidiDirection.LeftToRight),
        (4, BidiDirection.RightToLeft),
    ];

    /// <summary>Checks the line levels (L1) and the visual order (L2) of the whole paragraph as one line; null when they agree with the file.</summary>
    private static string? Compare(BidiParagraph paragraph, List<int>? unitToCodePoint, int[] expectedLevels, int[] expectedOrder)
    {
        var length = paragraph.Length;
        var levels = new byte[length];
        paragraph.GetLineLevels(0, length, levels);
        var order = new int[length];
        paragraph.GetVisualOrder(0, length, order);

        // The file counts characters, not UTF-16 units: look at the first unit of each.
        var codePointCount = unitToCodePoint is null ? length : unitToCodePoint[^1] + 1;
        if (length == 0)
        {
            codePointCount = 0;
        }

        if (expectedLevels.Length != codePointCount)
        {
            return $"the file lists {expectedLevels.Length} levels for {codePointCount} characters";
        }

        var firstUnit = new int[codePointCount];
        for (var unit = length - 1; unit >= 0; unit--)
        {
            firstUnit[unitToCodePoint is null ? unit : unitToCodePoint[unit]] = unit;
        }

        for (var c = 0; c < codePointCount; c++)
        {
            var unit = firstUnit[c];
            var removed = paragraph.IsRemoved(unit);
            if (expectedLevels[c] < 0 != removed)
            {
                return $"character {c} is {(removed ? "removed" : "kept")} but the file says {(expectedLevels[c] < 0 ? "x" : "a level")}";
            }

            if (!removed && levels[unit] != expectedLevels[c])
            {
                return $"character {c} has level {levels[unit]}, expected {expectedLevels[c]}";
            }
        }

        var actualOrder = new List<int>();
        foreach (var unit in order)
        {
            if (unitToCodePoint is not null && unit > 0 && unitToCodePoint[unit] == unitToCodePoint[unit - 1])
            {
                continue; // the second unit of a surrogate pair
            }

            if (!paragraph.IsRemoved(unit))
            {
                actualOrder.Add(unitToCodePoint is null ? unit : unitToCodePoint[unit]);
            }
        }

        if (!actualOrder.ToArray().AsSpan().SequenceEqual(expectedOrder))
        {
            return $"visual order {string.Join(' ', actualOrder)}, expected {string.Join(' ', expectedOrder)}";
        }

        return null;
    }

    /// <summary>Parses a list of numbers where <c>x</c> (a character removed by X9) is -1.</summary>
    private static int[] ParseLevels(string text)
    {
        var tokens = text.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        var result = new int[tokens.Length];
        for (var i = 0; i < tokens.Length; i++)
        {
            result[i] = tokens[i] == "x" ? -1 : int.Parse(tokens[i], CultureInfo.InvariantCulture);
        }

        return result;
    }

    private static void AddFailure(List<string> failures, string message)
    {
        if (failures.Count < MaxFailuresShown)
        {
            failures.Add(message);
        }
        else if (failures.Count == MaxFailuresShown)
        {
            failures.Add("...");
        }
    }

    private static void Finish(string file, int checks, List<string> failures)
    {
        Assert.True(checks > 0, file + " had no test lines");        if (failures.Count > 0)
        {
            Assert.Fail($"{file}: failures (first ten shown) out of {checks} checks:\n" + string.Join('\n', failures));
        }
    }
}

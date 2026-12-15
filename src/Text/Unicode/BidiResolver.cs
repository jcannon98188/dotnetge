using System;
using System.Collections.Generic;

namespace DotNetGE.Text.Unicode;

/// <summary>
/// The resolution half of the Unicode Bidirectional Algorithm (UAX #9, Unicode 17): rules P2 and P3 (paragraph level), X1 to X10
/// (explicit levels and isolating run sequences), W1 to W7, N0 to N2 (bracket pairs and neutrals) and I1 and I2. It works on one
/// paragraph given as one bidirectional class per element (a code point), plus the code points when brackets should be paired.
/// </summary>
internal static class BidiResolver
{
    private const int MaxDepth = 125;
    private const int MaxBracketDepth = 63;

    private struct StackEntry
    {
        public byte Level;
        public BidiClass Override; // L or R, or ON for neutral
        public bool Isolate;
    }

    /// <summary>Resolves the embedding levels of one paragraph (before rule L1). Characters removed by X9 get the level of the character before them.</summary>
    /// <param name="original">The bidirectional class of each element.</param>
    /// <param name="codePoints">The code point of each element, or <see langword="null"/> when none are known (no bracket pairing then).</param>
    /// <param name="direction">The requested paragraph direction.</param>
    /// <param name="paragraphLevel">The resolved paragraph embedding level.</param>
    public static byte[] Resolve(BidiClass[] original, int[]? codePoints, BidiDirection direction, out byte paragraphLevel)
    {
        var count = original.Length;
        var resolved = new byte[count];
        var matchingPdi = new int[count];
        var matchingInitiator = new int[count];
        MatchIsolates(original, matchingPdi, matchingInitiator);

        paragraphLevel = direction switch
        {
            BidiDirection.LeftToRight => 0,
            BidiDirection.RightToLeft => 1,
            _ => FirstStrongLevel(original, matchingPdi, 0, count),
        };

        if (count == 0)
        {
            return resolved;
        }

        var levels = new byte[count];
        var classes = (BidiClass[])original.Clone();
        ExplicitLevels(original, classes, levels, matchingPdi, paragraphLevel);
        Array.Copy(levels, resolved, count);

        // X9: the characters that take no part in the rest of the algorithm.
        var kept = new int[count];
        var keptCount = 0;
        var keptPosition = new int[count];
        for (var i = 0; i < count; i++)
        {
            keptPosition[i] = -1;
            if (!IsRemoved(original[i]))
            {
                keptPosition[i] = keptCount;
                kept[keptCount++] = i;
            }
        }

        // BD13: level runs, as ranges of positions in the kept list.
        var runStarts = new List<int>();
        var runOfPosition = new int[keptCount];
        for (var p = 0; p < keptCount; p++)
        {
            if (p == 0 || levels[kept[p]] != levels[kept[p - 1]])
            {
                runStarts.Add(p);
            }

            runOfPosition[p] = runStarts.Count - 1;
        }

        var sequence = new List<int>();
        for (var r = 0; r < runStarts.Count; r++)
        {
            var firstChar = kept[runStarts[r]];
            if (original[firstChar] == BidiClass.PDI && matchingInitiator[firstChar] >= 0)
            {
                continue;
            }

            // Chain the runs of one isolating run sequence.
            sequence.Clear();
            var run = r;
            while (true)
            {
                var end = run + 1 < runStarts.Count ? runStarts[run + 1] : keptCount;
                for (var p = runStarts[run]; p < end; p++)
                {
                    sequence.Add(kept[p]);
                }

                var last = kept[end - 1];
                if (IsIsolateInitiator(original[last]) && matchingPdi[last] >= 0)
                {
                    run = runOfPosition[keptPosition[matchingPdi[last]]];
                    continue;
                }

                break;
            }

            ResolveSequence(original, classes, codePoints, levels, resolved, sequence, keptPosition, kept, keptCount, paragraphLevel);
        }

        // The characters removed by X9 take the level of the character before them (the paragraph level at the start).
        for (var i = 0; i < count; i++)
        {
            if (IsRemoved(original[i]))
            {
                resolved[i] = i == 0 ? paragraphLevel : resolved[i - 1];
            }
        }

        return resolved;
    }

    public static bool IsRemoved(BidiClass value) =>
        value is BidiClass.RLE or BidiClass.LRE or BidiClass.RLO or BidiClass.LRO or BidiClass.PDF or BidiClass.BN;

    public static bool IsIsolateInitiator(BidiClass value) => value is BidiClass.LRI or BidiClass.RLI or BidiClass.FSI;

    private static bool IsNeutralOrIsolate(BidiClass value) =>
        value is BidiClass.B or BidiClass.S or BidiClass.WS or BidiClass.ON or BidiClass.FSI or BidiClass.LRI or BidiClass.RLI or BidiClass.PDI;

    /// <summary>BD9: pairs each isolate initiator with its matching PDI.</summary>
    private static void MatchIsolates(BidiClass[] original, int[] matchingPdi, int[] matchingInitiator)
    {
        var open = new Stack<int>();
        for (var i = 0; i < original.Length; i++)
        {
            matchingPdi[i] = -1;
            matchingInitiator[i] = -1;
            if (IsIsolateInitiator(original[i]))
            {
                open.Push(i);
            }
            else if (original[i] == BidiClass.PDI && open.Count > 0)
            {
                var initiator = open.Pop();
                matchingPdi[initiator] = i;
                matchingInitiator[i] = initiator;
            }
            else if (original[i] == BidiClass.B)
            {
                open.Clear();
            }
        }
    }

    /// <summary>P2 and P3: the level (0 or 1) of the first strong character from <paramref name="start"/>, skipping isolates; 0 when there is none.</summary>
    private static byte FirstStrongLevel(BidiClass[] original, int[] matchingPdi, int start, int endExclusive)
    {
        for (var i = start; i < endExclusive; i++)
        {
            var value = original[i];
            if (value == BidiClass.L)
            {
                return 0;
            }

            if (value is BidiClass.R or BidiClass.AL)
            {
                return 1;
            }

            if (IsIsolateInitiator(value))
            {
                if (matchingPdi[i] < 0)
                {
                    return 0;
                }

                i = matchingPdi[i];
            }
        }

        return 0;
    }

    /// <summary>X1 to X8: assigns an explicit embedding level to every character and applies directional overrides to the working classes.</summary>
    private static void ExplicitLevels(BidiClass[] original, BidiClass[] classes, byte[] levels, int[] matchingPdi, byte paragraphLevel)
    {
        var stack = new StackEntry[MaxDepth + 2];
        var depth = 0;
        stack[depth++] = new StackEntry { Level = paragraphLevel, Override = BidiClass.ON, Isolate = false };
        var overflowIsolates = 0;
        var overflowEmbeddings = 0;
        var validIsolates = 0;

        for (var i = 0; i < original.Length; i++)
        {
            var value = original[i];
            ref var top = ref stack[depth - 1];
            switch (value)
            {
                case BidiClass.RLE:
                case BidiClass.LRE:
                case BidiClass.RLO:
                case BidiClass.LRO:
                    levels[i] = top.Level;
                    var rightToLeft = value is BidiClass.RLE or BidiClass.RLO;
                    var embeddingLevel = NextLevel(top.Level, rightToLeft);
                    if (embeddingLevel <= MaxDepth && overflowIsolates == 0 && overflowEmbeddings == 0)
                    {
                        stack[depth++] = new StackEntry
                        {
                            Level = (byte)embeddingLevel,
                            Override = value == BidiClass.RLO ? BidiClass.R : value == BidiClass.LRO ? BidiClass.L : BidiClass.ON,
                            Isolate = false,
                        };
                    }
                    else if (overflowIsolates == 0)
                    {
                        overflowEmbeddings++;
                    }

                    break;

                case BidiClass.RLI:
                case BidiClass.LRI:
                case BidiClass.FSI:
                    levels[i] = top.Level;
                    if (top.Override != BidiClass.ON)
                    {
                        classes[i] = top.Override;
                    }

                    var isolateRightToLeft = value == BidiClass.RLI
                        || (value == BidiClass.FSI && FirstStrongLevel(original, matchingPdi, i + 1, matchingPdi[i] >= 0 ? matchingPdi[i] : original.Length) == 1);
                    var isolateLevel = NextLevel(top.Level, isolateRightToLeft);
                    if (isolateLevel <= MaxDepth && overflowIsolates == 0 && overflowEmbeddings == 0)
                    {
                        validIsolates++;
                        stack[depth++] = new StackEntry { Level = (byte)isolateLevel, Override = BidiClass.ON, Isolate = true };
                    }
                    else
                    {
                        overflowIsolates++;
                    }

                    break;

                case BidiClass.PDI:
                    if (overflowIsolates > 0)
                    {
                        overflowIsolates--;
                    }
                    else if (validIsolates > 0)
                    {
                        overflowEmbeddings = 0;
                        while (!stack[depth - 1].Isolate)
                        {
                            depth--;
                        }

                        depth--;
                        validIsolates--;
                    }

                    levels[i] = stack[depth - 1].Level;
                    if (stack[depth - 1].Override != BidiClass.ON)
                    {
                        classes[i] = stack[depth - 1].Override;
                    }

                    break;

                case BidiClass.PDF:
                    levels[i] = top.Level;
                    if (overflowIsolates > 0)
                    {
                        break;
                    }

                    if (overflowEmbeddings > 0)
                    {
                        overflowEmbeddings--;
                    }
                    else if (!top.Isolate && depth >= 2)
                    {
                        depth--;
                    }

                    break;

                case BidiClass.B:
                    // X8: a paragraph separator ends every embedding, override and isolate.
                    levels[i] = paragraphLevel;
                    depth = 1;
                    overflowIsolates = 0;
                    overflowEmbeddings = 0;
                    validIsolates = 0;
                    break;

                case BidiClass.BN:
                    levels[i] = top.Level;
                    break;

                default:
                    levels[i] = top.Level;
                    if (top.Override != BidiClass.ON)
                    {
                        classes[i] = top.Override;
                    }

                    break;
            }
        }
    }

    private static int NextLevel(byte level, bool rightToLeft) => rightToLeft ? (level + 1) | 1 : (level + 2) & ~1;

    private static BidiClass Strong(BidiClass value) => value == BidiClass.L ? BidiClass.L : BidiClass.R;

    /// <summary>Applies W1 to W7, N0 to N2 and I1 to I2 to one isolating run sequence.</summary>
    private static void ResolveSequence(
        BidiClass[] original,
        BidiClass[] classes,
        int[]? codePoints,
        byte[] levels,
        byte[] resolved,
        List<int> sequence,
        int[] keptPosition,
        int[] kept,
        int keptCount,
        byte paragraphLevel)
    {
        var length = sequence.Count;
        var first = sequence[0];
        var last = sequence[length - 1];
        var level = levels[first];

        // X10: start and end of sequence types, from the higher of the two levels at each boundary.
        var firstPosition = keptPosition[first];
        var before = firstPosition > 0 ? levels[kept[firstPosition - 1]] : paragraphLevel;
        var lastPosition = keptPosition[last];
        var after = lastPosition + 1 < keptCount && !IsIsolateInitiator(original[last]) ? levels[kept[lastPosition + 1]] : paragraphLevel;
        var sos = (Math.Max(level, before) & 1) == 1 ? BidiClass.R : BidiClass.L;
        var eos = (Math.Max(level, after) & 1) == 1 ? BidiClass.R : BidiClass.L;
        var embedding = (level & 1) == 1 ? BidiClass.R : BidiClass.L;

        var t = new BidiClass[length];
        for (var j = 0; j < length; j++)
        {
            t[j] = classes[sequence[j]];
        }

        // W1: non-spacing marks take the class of the character before them.
        for (var j = 0; j < length; j++)
        {
            if (t[j] == BidiClass.NSM)
            {
                t[j] = j == 0 ? sos : IsIsolateInitiator(t[j - 1]) || t[j - 1] == BidiClass.PDI ? BidiClass.ON : t[j - 1];
            }
        }

        // W2: European numbers after Arabic letters are Arabic numbers.
        var strong = sos;
        for (var j = 0; j < length; j++)
        {
            if (t[j] is BidiClass.L or BidiClass.R or BidiClass.AL)
            {
                strong = t[j];
            }
            else if (t[j] == BidiClass.EN && strong == BidiClass.AL)
            {
                t[j] = BidiClass.AN;
            }
        }

        // W3
        for (var j = 0; j < length; j++)
        {
            if (t[j] == BidiClass.AL)
            {
                t[j] = BidiClass.R;
            }
        }

        // W4: a single separator between two numbers of the same type joins them.
        for (var j = 1; j < length - 1; j++)
        {
            if (t[j] == BidiClass.ES && t[j - 1] == BidiClass.EN && t[j + 1] == BidiClass.EN)
            {
                t[j] = BidiClass.EN;
            }
            else if (t[j] == BidiClass.CS && t[j - 1] == t[j + 1] && t[j - 1] is BidiClass.EN or BidiClass.AN)
            {
                t[j] = t[j - 1];
            }
        }

        // W5: terminators next to European numbers are European numbers.
        for (var j = 0; j < length; j++)
        {
            if (t[j] != BidiClass.ET)
            {
                continue;
            }

            var end = j;
            while (end < length && t[end] == BidiClass.ET)
            {
                end++;
            }

            if ((j > 0 && t[j - 1] == BidiClass.EN) || (end < length && t[end] == BidiClass.EN))
            {
                for (var k = j; k < end; k++)
                {
                    t[k] = BidiClass.EN;
                }
            }

            j = end - 1;
        }

        // W6, W7
        strong = sos;
        for (var j = 0; j < length; j++)
        {
            if (t[j] is BidiClass.ES or BidiClass.ET or BidiClass.CS)
            {
                t[j] = BidiClass.ON;
            }
            else if (t[j] is BidiClass.L or BidiClass.R)
            {
                strong = t[j];
            }
            else if (t[j] == BidiClass.EN && strong == BidiClass.L)
            {
                t[j] = BidiClass.L;
            }
        }

        if (codePoints is not null)
        {
            PairBrackets(original, codePoints, sequence, t, sos, embedding);
        }

        // N1, N2: neutrals take the direction of the strong text around them when it agrees, else the embedding direction.
        for (var j = 0; j < length; j++)
        {
            if (!IsNeutralOrIsolate(t[j]))
            {
                continue;
            }

            var end = j;
            while (end < length && IsNeutralOrIsolate(t[end]))
            {
                end++;
            }

            var leading = j == 0 ? sos : Strong(t[j - 1]);
            var trailing = end == length ? eos : Strong(t[end]);
            var direction = leading == trailing ? leading : embedding;
            for (var k = j; k < end; k++)
            {
                t[k] = direction;
            }

            j = end - 1;
        }

        // I1, I2
        for (var j = 0; j < length; j++)
        {
            var value = t[j];
            var resolvedLevel = level;
            if ((level & 1) == 0)
            {
                if (value == BidiClass.R)
                {
                    resolvedLevel = (byte)(level + 1);
                }
                else if (value is BidiClass.AN or BidiClass.EN)
                {
                    resolvedLevel = (byte)(level + 2);
                }
            }
            else if (value is BidiClass.L or BidiClass.EN or BidiClass.AN)
            {
                resolvedLevel = (byte)(level + 1);
            }

            resolved[sequence[j]] = resolvedLevel;
        }
    }

    /// <summary>N0: brackets that pair up (BD16) take the direction of their contents or of the context before them.</summary>
    private static void PairBrackets(BidiClass[] original, int[] codePoints, List<int> sequence, BidiClass[] t, BidiClass sos, BidiClass embedding)
    {
        var length = t.Length;
        var pairs = FindBracketPairs(codePoints, sequence, t);
        if (pairs.Count == 0)
        {
            return;
        }

        foreach (var (open, close) in pairs)
        {
            var foundEmbedding = false;
            var foundOpposite = false;
            for (var j = open + 1; j < close; j++)
            {
                if (t[j] is BidiClass.L or BidiClass.R or BidiClass.EN or BidiClass.AN)
                {
                    if (Strong(t[j]) == embedding)
                    {
                        foundEmbedding = true;
                        break;
                    }

                    foundOpposite = true;
                }
            }

            BidiClass? result = null;
            if (foundEmbedding)
            {
                result = embedding;
            }
            else if (foundOpposite)
            {
                var context = sos;
                for (var j = open - 1; j >= 0; j--)
                {
                    if (t[j] is BidiClass.L or BidiClass.R or BidiClass.EN or BidiClass.AN)
                    {
                        context = Strong(t[j]);
                        break;
                    }
                }

                result = context;
            }

            if (result is not { } direction)
            {
                continue;
            }

            t[open] = direction;
            t[close] = direction;

            // Marks that followed a bracket take its new direction.
            foreach (var bracket in new[] { open, close })
            {
                for (var j = bracket + 1; j < length && original[sequence[j]] == BidiClass.NSM; j++)
                {
                    t[j] = direction;
                }
            }
        }
    }

    /// <summary>BD14 to BD16: the bracket pairs of an isolating run sequence, sorted by the position of the opening bracket.</summary>
    private static List<(int Open, int Close)> FindBracketPairs(int[] codePoints, List<int> sequence, BidiClass[] t)
    {
        var pairs = new List<(int Open, int Close)>();
        var stackPair = new int[MaxBracketDepth];
        var stackPosition = new int[MaxBracketDepth];
        var depth = 0;
        for (var j = 0; j < t.Length; j++)
        {
            if (t[j] != BidiClass.ON)
            {
                continue;
            }

            var codePoint = codePoints[sequence[j]];
            var type = UnicodeData.GetBracketType(codePoint);
            if (type == BracketType.None || !UnicodeData.TryGetBracket(codePoint, out var canonical, out var pair))
            {
                continue;
            }

            if (type == BracketType.Open)
            {
                if (depth == MaxBracketDepth)
                {
                    pairs.Clear();
                    return pairs;
                }

                stackPair[depth] = pair;
                stackPosition[depth] = j;
                depth++;
            }
            else
            {
                for (var s = depth - 1; s >= 0; s--)
                {
                    if (stackPair[s] == canonical)
                    {
                        pairs.Add((stackPosition[s], j));
                        depth = s;
                        break;
                    }
                }
            }
        }

        pairs.Sort(static (a, b) => a.Open.CompareTo(b.Open));
        return pairs;
    }
}

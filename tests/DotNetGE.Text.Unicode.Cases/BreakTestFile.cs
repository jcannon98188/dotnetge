using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DotNetGE.Text.Unicode.Cases;

/// <summary>One line of GraphemeBreakTest, WordBreakTest or LineBreakTest: the text and where the file says a break is allowed.</summary>
internal sealed class BreakTest
{
    public BreakTest(int lineNumber, string description, string text, bool[] expected)
    {
        LineNumber = lineNumber;
        Description = description;
        Text = text;
        Expected = expected;
    }

    public int LineNumber { get; }

    public string Description { get; }

    /// <summary>The text as UTF-16.</summary>
    public string Text { get; }

    /// <summary>For each UTF-16 position 0..Text.Length, whether the file allows a break before it (positions inside a surrogate pair are never breaks).</summary>
    public bool[] Expected { get; }

    /// <summary>Reads the lines of a break test file: <c>÷ 0020 × 0308 ÷ # comment</c>.</summary>
    public static IEnumerable<BreakTest> Parse(IEnumerable<string> lines)
    {
        var number = 0;
        foreach (var raw in lines)
        {
            number++;
            var hash = raw.IndexOf('#', StringComparison.Ordinal);
            var data = hash >= 0 ? raw[..hash] : raw;
            if (data.Trim().Length == 0)
            {
                continue;
            }

            var text = new StringBuilder();
            var expected = new List<bool>();
            foreach (var token in data.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (token == "÷" || token == "×")
                {
                    expected.Add(token == "÷");
                    continue;
                }

                var before = text.Length;
                text.Append(char.ConvertFromUtf32(int.Parse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture)));
                for (var i = before + 1; i < text.Length; i++)
                {
                    expected.Add(false);
                }
            }

            yield return new BreakTest(number, raw[(hash >= 0 ? hash + 1 : 0)..].Trim(), text.ToString(), expected.ToArray());
        }
    }
}

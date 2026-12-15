using System;
using System.Collections.Generic;
using System.Text;

namespace DotNetGE.Tools.Bindgen;

/// <summary>One object-like <c>#define</c>: its name and the raw text of its value.</summary>
internal sealed record CDefine(string Name, string Value);

internal enum TokenKind
{
    Identifier,
    Number,
    String,
    Char,
    Punct,
}

internal readonly record struct Token(TokenKind Kind, string Text)
{
    public bool Is(string text) => Kind is TokenKind.Identifier or TokenKind.Punct && Text == text;

    public override string ToString() => Text;
}

/// <summary>
/// Reads a C header the way the generator needs: comments gone, continuation lines joined, <c>#define</c> lines collected, and the
/// C++-only blocks (<c>#ifdef __cplusplus</c>) dropped. Any other conditional is read as true, and its <c>#else</c> is refused, because a
/// header the generator reads must not depend on the build it was meant for.
/// </summary>
internal static class CPreprocessor
{
    public static (string Code, List<CDefine> Defines) Process(string text, string fileName)
    {
        var lines = StripComments(text).Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\\\n", " ", StringComparison.Ordinal).Split('\n');
        var code = new StringBuilder();
        var defines = new List<CDefine>();
        var stack = new List<Conditional>();
        for (var number = 0; number < lines.Length; number++)
        {
            var line = lines[number].Trim();
            var skipping = stack.Exists(c => c.Skipping);
            if (!line.StartsWith('#'))
            {
                if (!skipping)
                {
                    code.Append(lines[number]).Append('\n');
                }

                continue;
            }

            var directive = line[1..].TrimStart();
            var split = 0;
            while (split < directive.Length && (char.IsAsciiLetterOrDigit(directive[split]) || directive[split] == '_'))
            {
                split++;
            }

            var name = directive[..split];
            var rest = directive[split..].Trim();
            switch (name)
            {
                case "ifdef" or "ifndef" or "if":
                    stack.Add(IsCplusplusTest(name, rest));
                    break;
                case "elif":
                    throw new BindgenException($"{fileName}({number + 1}): '#elif' is not supported: the headers the generator reads must not depend on the build.");
                case "else":
                    if (stack.Count == 0)
                    {
                        throw new BindgenException($"{fileName}({number + 1}): '#else' without a conditional.");
                    }

                    if (!stack[^1].Cplusplus)
                    {
                        throw new BindgenException($"{fileName}({number + 1}): '#else' of a conditional other than __cplusplus is not supported.");
                    }

                    stack[^1] = stack[^1] with { Skipping = !stack[^1].Skipping };
                    break;
                case "endif":
                    if (stack.Count == 0)
                    {
                        throw new BindgenException($"{fileName}({number + 1}): '#endif' without a conditional.");
                    }

                    stack.RemoveAt(stack.Count - 1);
                    break;
                case "define" when !skipping:
                    AddDefine(rest, defines);
                    break;
            }
        }

        return (code.ToString(), defines);
    }

    private static Conditional IsCplusplusTest(string directive, string rest)
    {
        var cplusplus = directive == "ifdef" && rest == "__cplusplus"
            || directive == "if" && (rest == "defined(__cplusplus)" || rest == "defined __cplusplus");

        // A C++-only block is skipped, and only it may have an #else; any other conditional is read as true.
        return new Conditional(cplusplus, cplusplus);
    }

    private static void AddDefine(string rest, List<CDefine> defines)
    {
        var end = 0;
        while (end < rest.Length && (char.IsAsciiLetterOrDigit(rest[end]) || rest[end] == '_'))
        {
            end++;
        }

        if (end == 0 || end < rest.Length && rest[end] == '(')
        {
            return; // a function-like macro
        }

        defines.Add(new CDefine(rest[..end], rest[end..].Trim()));
    }

    private readonly record struct Conditional(bool Skipping, bool Cplusplus);

    private static string StripComments(string text)
    {
        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '"' || c == '\'')
            {
                var start = i++;
                while (i < text.Length && text[i] != c && text[i] != '\n')
                {
                    i += text[i] == '\\' ? 2 : 1;
                }

                result.Append(text, start, Math.Min(i + 1, text.Length) - start);
            }
            else if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                var end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                var stop = end < 0 ? text.Length : end + 2;
                for (var k = i; k < stop; k++)
                {
                    if (text[k] == '\n')
                    {
                        result.Append('\n');
                    }
                }

                result.Append(' ');
                i = stop - 1;
            }
            else if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                while (i < text.Length && text[i] != '\n')
                {
                    i++;
                }

                i--;
            }
            else
            {
                result.Append(c);
            }
        }

        return result.ToString();
    }
}

/// <summary>Splits C source (already through <see cref="CPreprocessor"/>) into identifiers, numbers, strings and punctuation.</summary>
internal static class CLexer
{
    public static List<Token> Lex(string code)
    {
        var tokens = new List<Token>();
        var i = 0;
        while (i < code.Length)
        {
            var c = code[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (char.IsAsciiLetter(c) || c == '_')
            {
                var start = i;
                while (i < code.Length && (char.IsAsciiLetterOrDigit(code[i]) || code[i] == '_'))
                {
                    i++;
                }

                tokens.Add(new Token(TokenKind.Identifier, code[start..i]));
            }
            else if (char.IsAsciiDigit(c) || c == '.' && i + 1 < code.Length && char.IsAsciiDigit(code[i + 1]))
            {
                var start = i;
                while (i < code.Length && (char.IsAsciiLetterOrDigit(code[i]) || code[i] == '.' || code[i] == '_'))
                {
                    i++;
                }

                tokens.Add(new Token(TokenKind.Number, code[start..i]));
            }
            else if (c == '"' || c == '\'')
            {
                var start = i++;
                while (i < code.Length && code[i] != c)
                {
                    i += code[i] == '\\' ? 2 : 1;
                }

                i = Math.Min(i + 1, code.Length);
                tokens.Add(new Token(c == '"' ? TokenKind.String : TokenKind.Char, code[start..i]));
            }
            else if (c == '.' && i + 2 < code.Length && code[i + 1] == '.' && code[i + 2] == '.')
            {
                tokens.Add(new Token(TokenKind.Punct, "..."));
                i += 3;
            }
            else if (i + 1 < code.Length && Two(code[i], code[i + 1]))
            {
                tokens.Add(new Token(TokenKind.Punct, code.Substring(i, 2)));
                i += 2;
            }
            else
            {
                tokens.Add(new Token(TokenKind.Punct, c.ToString()));
                i++;
            }
        }

        return tokens;
    }

    private static bool Two(char a, char b) =>
        (a, b) is ('<', '<') or ('>', '>') or ('=', '=') or ('!', '=') or ('<', '=') or ('>', '=') or ('&', '&') or ('|', '|');
}

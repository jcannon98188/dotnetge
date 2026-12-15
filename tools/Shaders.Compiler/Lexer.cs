using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DotNetGE.Shaders.Compiler;

internal enum TokenKind
{
    EndOfFile,
    Ident,
    IntLiteral,
    FloatLiteral,
    Amp,
    AmpAmp,
    Arrow,
    At,
    Slash,
    Bang,
    LBracket,
    RBracket,
    LBrace,
    RBrace,
    Colon,
    Comma,
    EqEq,
    BangEq,
    Gt,
    GtEq,
    GtGt,
    Lt,
    LtEq,
    LtLt,
    Percent,
    Dot,
    Minus,
    MinusMinus,
    Plus,
    PlusPlus,
    Pipe,
    PipePipe,
    LParen,
    RParen,
    Semi,
    Star,
    Tilde,
    Underscore,
    Caret,
    Eq,
    PlusEq,
    MinusEq,
    StarEq,
    SlashEq,
    PercentEq,
    AmpEq,
    PipeEq,
    CaretEq,
    GtGtEq,
    LtLtEq,
    TemplateStart,
    TemplateEnd,
}

internal readonly record struct Token(TokenKind Kind, int Start, int Length, string Text)
{
    public int End => Start + Length;
}

/// <summary>Turns WGSL text into tokens: comments and blankspace skipped, template lists discovered (WGSL section 3.9), lexical errors reported.</summary>
internal sealed partial class Lexer
{
    private readonly SourceText _source;
    private readonly DiagnosticBag _diagnostics;

    private Lexer(SourceText source, DiagnosticBag diagnostics)
    {
        _source = source;
        _diagnostics = diagnostics;
    }

    public static List<Token> Tokenize(SourceText source, DiagnosticBag diagnostics)
    {
        var lexer = new Lexer(source, diagnostics);
        var tokens = lexer.Scan();
        DiscoverTemplateLists(tokens);
        return tokens;
    }

    private static bool IsBlankspace(char c) => c is >= '\t' and <= '\r' or ' ' or '\u0085' or '\u200E' or '\u200F' or '\u2028' or '\u2029';

    private List<Token> Scan()
    {
        var text = _source.Text;
        var tokens = new List<Token>();
        var i = 0;
        while (true)
        {
            while (i < text.Length && IsBlankspace(text[i]))
            {
                i++;
            }

            if (i >= text.Length)
            {
                break;
            }

            var c = text[i];
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                while (i < text.Length && !SourceText.IsLineBreak(text[i]))
                {
                    i++;
                }

                continue;
            }

            if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                var start = i;
                var depth = 1;
                i += 2;
                while (i < text.Length && depth > 0)
                {
                    if (text[i] == '/' && i + 1 < text.Length && text[i + 1] == '*')
                    {
                        depth++;
                        i += 2;
                    }
                    else if (text[i] == '*' && i + 1 < text.Length && text[i + 1] == '/')
                    {
                        depth--;
                        i += 2;
                    }
                    else
                    {
                        i++;
                    }
                }

                if (depth > 0)
                {
                    _diagnostics.Report(Diagnostics.UnterminatedComment, _source.Span(start, 2), "The block comment that starts here is never closed.");
                }

                continue;
            }

            if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1])))
            {
                i = ScanNumber(tokens, i);
                continue;
            }

            if (IsIdentStart(text, i, out var startLength))
            {
                var start = i;
                i += startLength;
                while (i < text.Length && IsIdentContinue(text, i, out var length))
                {
                    i += length;
                }

                var word = text.Substring(start, i - start);
                if (word == "_")
                {
                    tokens.Add(new Token(TokenKind.Underscore, start, 1, word));
                }
                else
                {
                    if (word.StartsWith("__", StringComparison.Ordinal))
                    {
                        _diagnostics.Report(Diagnostics.InvalidIdentifier, _source.Span(start, word.Length), $"'{word}' starts with two underscores.");
                    }

                    tokens.Add(new Token(TokenKind.Ident, start, word.Length, word));
                }

                continue;
            }

            var (kind, length2) = ScanPunctuation(text, i);
            if (kind is null)
            {
                _diagnostics.Report(Diagnostics.UnexpectedCharacter, _source.Span(i, 1), $"The character '{Printable(text, i)}' is not part of WGSL.");
                i += char.IsHighSurrogate(c) && i + 1 < text.Length ? 2 : 1;
                continue;
            }

            tokens.Add(new Token(kind.Value, i, length2, text.Substring(i, length2)));
            i += length2;
        }

        tokens.Add(new Token(TokenKind.EndOfFile, text.Length, 0, string.Empty));
        return tokens;
    }

    private static string Printable(string text, int i)
    {
        var c = text[i];
        return c < ' ' || c == '\u007f' ? string.Create(CultureInfo.InvariantCulture, $"U+{(int)c:X4}") : c.ToString();
    }

    private int ScanNumber(List<Token> tokens, int start)
    {
        var text = _source.Text;
        var best = 0;
        var isFloat = false;
        foreach (var (regex, float_) in new[] { (HexFloat(), true), (HexInt(), false), (DecFloat(), true), (DecInt(), false) })
        {
            var m = regex.Match(text, start);
            if (m.Success && m.Index == start && m.Length > best)
            {
                best = m.Length;
                isFloat = float_;
            }
        }

        var end = start + best;
        if (best == 0 || (end < text.Length && IsIdentContinue(text, end, out _)))
        {
            var stop = Math.Max(end, start + 1);
            while (stop < text.Length && (char.IsAsciiLetterOrDigit(text[stop]) || text[stop] == '_'))
            {
                stop++;
            }

            _diagnostics.Report(Diagnostics.InvalidNumericLiteral, _source.Span(start, stop - start), $"'{text.Substring(start, stop - start)}' is not a valid numeric literal.");
            return stop;
        }

        tokens.Add(new Token(isFloat ? TokenKind.FloatLiteral : TokenKind.IntLiteral, start, best, text.Substring(start, best)));
        return end;
    }

    [GeneratedRegex(@"\G0[xX](?:[0-9a-fA-F]*\.[0-9a-fA-F]+(?:[pP][+-]?[0-9]+[fh]?)?|[0-9a-fA-F]+\.[0-9a-fA-F]*(?:[pP][+-]?[0-9]+[fh]?)?|[0-9a-fA-F]+[pP][+-]?[0-9]+[fh]?)", RegexOptions.CultureInvariant)]
    private static partial Regex HexFloat();

    [GeneratedRegex(@"\G0[xX][0-9a-fA-F]+[iu]?", RegexOptions.CultureInvariant)]
    private static partial Regex HexInt();

    [GeneratedRegex(@"\G(?:0[fh]|[1-9][0-9]*[fh]|[0-9]*\.[0-9]+(?:[eE][+-]?[0-9]+)?[fh]?|[0-9]+\.[0-9]*(?:[eE][+-]?[0-9]+)?[fh]?|[0-9]+[eE][+-]?[0-9]+[fh]?)", RegexOptions.CultureInvariant)]
    private static partial Regex DecFloat();

    [GeneratedRegex(@"\G(?:0[iu]?|[1-9][0-9]*[iu]?)", RegexOptions.CultureInvariant)]
    private static partial Regex DecInt();

    private static bool IsIdentStart(string text, int i, out int length)
    {
        var c = text[i];
        if (c == '_')
        {
            length = 1;
            return true;
        }

        if (c < 0x80)
        {
            length = 1;
            return char.IsAsciiLetter(c);
        }

        if (Rune.TryGetRuneAt(text, i, out var rune))
        {
            length = rune.Utf16SequenceLength;
            return Rune.GetUnicodeCategory(rune) is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
                or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.LetterNumber;
        }

        length = 1;
        return false;
    }

    private static bool IsIdentContinue(string text, int i, out int length)
    {
        if (IsIdentStart(text, i, out length))
        {
            return true;
        }

        var c = text[i];
        if (c < 0x80)
        {
            length = 1;
            return char.IsAsciiDigit(c);
        }

        if (Rune.TryGetRuneAt(text, i, out var rune))
        {
            length = rune.Utf16SequenceLength;
            return Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.DecimalDigitNumber
                or UnicodeCategory.ConnectorPunctuation || rune.Value == 0xB7;
        }

        length = 1;
        return false;
    }

    private static (TokenKind? Kind, int Length) ScanPunctuation(string text, int i)
    {
        char At(int k) => i + k < text.Length ? text[i + k] : '\0';
        var c = text[i];
        var n = At(1);
        var n2 = At(2);
        switch (c)
        {
            case '&': return n == '&' ? (TokenKind.AmpAmp, 2) : n == '=' ? (TokenKind.AmpEq, 2) : (TokenKind.Amp, 1);
            case '-': return n == '>' ? (TokenKind.Arrow, 2) : n == '-' ? (TokenKind.MinusMinus, 2) : n == '=' ? (TokenKind.MinusEq, 2) : (TokenKind.Minus, 1);
            case '@': return (TokenKind.At, 1);
            case '/': return n == '=' ? (TokenKind.SlashEq, 2) : (TokenKind.Slash, 1);
            case '!': return n == '=' ? (TokenKind.BangEq, 2) : (TokenKind.Bang, 1);
            case '[': return (TokenKind.LBracket, 1);
            case ']': return (TokenKind.RBracket, 1);
            case '{': return (TokenKind.LBrace, 1);
            case '}': return (TokenKind.RBrace, 1);
            case ':': return (TokenKind.Colon, 1);
            case ',': return (TokenKind.Comma, 1);
            case '=': return n == '=' ? (TokenKind.EqEq, 2) : (TokenKind.Eq, 1);
            case '>': return n == '>' ? (n2 == '=' ? (TokenKind.GtGtEq, 3) : (TokenKind.GtGt, 2)) : n == '=' ? (TokenKind.GtEq, 2) : (TokenKind.Gt, 1);
            case '<': return n == '<' ? (n2 == '=' ? (TokenKind.LtLtEq, 3) : (TokenKind.LtLt, 2)) : n == '=' ? (TokenKind.LtEq, 2) : (TokenKind.Lt, 1);
            case '%': return n == '=' ? (TokenKind.PercentEq, 2) : (TokenKind.Percent, 1);
            case '.': return (TokenKind.Dot, 1);
            case '+': return n == '+' ? (TokenKind.PlusPlus, 2) : n == '=' ? (TokenKind.PlusEq, 2) : (TokenKind.Plus, 1);
            case '|': return n == '|' ? (TokenKind.PipePipe, 2) : n == '=' ? (TokenKind.PipeEq, 2) : (TokenKind.Pipe, 1);
            case '(': return (TokenKind.LParen, 1);
            case ')': return (TokenKind.RParen, 1);
            case ';': return (TokenKind.Semi, 1);
            case '*': return n == '=' ? (TokenKind.StarEq, 2) : (TokenKind.Star, 1);
            case '~': return (TokenKind.Tilde, 1);
            case '^': return n == '=' ? (TokenKind.CaretEq, 2) : (TokenKind.Caret, 1);
            default: return (null, 0);
        }
    }

    /// <summary>
    /// WGSL section 3.9, template list discovery: marks which '&lt;' open a template list and which '&gt;' close one, splitting '&gt;&gt;',
    /// '&gt;=' and '&gt;&gt;=' when the first '&gt;' closes a list.
    /// </summary>
    private static void DiscoverTemplateLists(List<Token> tokens)
    {
        var pending = new Stack<(int Index, int Depth)>();
        var nesting = 0;
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            switch (token.Kind)
            {
                case TokenKind.Ident when i + 1 < tokens.Count && tokens[i + 1].Kind == TokenKind.Lt:
                    pending.Push((i + 1, nesting));
                    i++;
                    break;
                case TokenKind.LParen:
                case TokenKind.LBracket:
                    nesting++;
                    break;
                case TokenKind.RParen:
                case TokenKind.RBracket:
                    while (pending.Count > 0 && pending.Peek().Depth >= nesting)
                    {
                        pending.Pop();
                    }

                    nesting = Math.Max(0, nesting - 1);
                    break;
                case TokenKind.Gt or TokenKind.GtGt or TokenKind.GtEq or TokenKind.GtGtEq:
                    if (pending.Count > 0 && pending.Peek().Depth == nesting)
                    {
                        var open = pending.Pop().Index;
                        tokens[open] = tokens[open] with { Kind = TokenKind.TemplateStart };
                        if (token.Kind != TokenKind.Gt)
                        {
                            var rest = token.Text.Substring(1);
                            tokens[i] = new Token(TokenKind.TemplateEnd, token.Start, 1, ">");
                            var restKind = rest switch { ">" => TokenKind.Gt, "=" => TokenKind.Eq, ">=" => TokenKind.GtEq, _ => TokenKind.GtEq };
                            tokens.Insert(i + 1, new Token(restKind, token.Start + 1, rest.Length, rest));
                        }
                        else
                        {
                            tokens[i] = token with { Kind = TokenKind.TemplateEnd };
                        }
                    }

                    break;
                case TokenKind.AmpAmp:
                case TokenKind.PipePipe:
                    while (pending.Count > 0 && pending.Peek().Depth >= nesting)
                    {
                        pending.Pop();
                    }

                    break;
                case TokenKind.Semi:
                case TokenKind.LBrace:
                case TokenKind.Colon:
                case TokenKind.Eq:
                    pending.Clear();
                    nesting = 0;
                    break;
            }
        }
    }
}

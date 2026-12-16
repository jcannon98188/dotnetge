using System;
using System.Collections.Generic;
using System.Text;

namespace DotNetGE.Text.Localisation;

/// <summary>A MessageFormat 2 message that is not valid: a syntax error or a data-model error. <see cref="ErrorType"/> is the name the MF2 specification gives it.</summary>
internal sealed class Mf2Exception : Exception
{
    public Mf2Exception(string errorType, string detail)
        : base(errorType + ": " + detail)
    {
        ErrorType = errorType;
    }

    /// <summary>The MF2 error type: <c>syntax-error</c>, <c>variant-key-mismatch</c>, <c>missing-fallback-variant</c>, <c>missing-selector-annotation</c>, <c>duplicate-declaration</c>, <c>duplicate-option-name</c> or <c>duplicate-variant</c>.</summary>
    public string ErrorType { get; }
}

internal sealed class Mf2Literal
{
    public Mf2Literal(string value) => Value = value;

    public string Value { get; }
}

/// <summary>An option value or operand: a literal or a variable.</summary>
internal sealed class Mf2Operand
{
    public Mf2Operand(Mf2Literal? literal, string? variable)
    {
        Literal = literal;
        Variable = variable;
    }

    public Mf2Literal? Literal { get; }

    public string? Variable { get; }
}

internal sealed class Mf2Option
{
    public Mf2Option(string name, Mf2Operand value)
    {
        Name = name;
        Value = value;
    }

    public string Name { get; }

    public Mf2Operand Value { get; }
}

internal sealed class Mf2Function
{
    public Mf2Function(string name, List<Mf2Option> options)
    {
        Name = name;
        Options = options;
    }

    public string Name { get; }

    public List<Mf2Option> Options { get; }
}

internal sealed class Mf2Expression
{
    public Mf2Expression(Mf2Operand? operand, Mf2Function? function)
    {
        Operand = operand;
        Function = function;
    }

    public Mf2Operand? Operand { get; }

    public Mf2Function? Function { get; }
}

internal enum Mf2MarkupKind
{
    Open,
    Close,
    Standalone,
}

internal sealed class Mf2Markup
{
    public Mf2Markup(Mf2MarkupKind kind, string name, List<Mf2Option> options)
    {
        Kind = kind;
        Name = name;
        Options = options;
    }

    public Mf2MarkupKind Kind { get; }

    public string Name { get; }

    public List<Mf2Option> Options { get; }
}

/// <summary>One piece of a pattern: text, an expression or markup.</summary>
internal sealed class Mf2Part
{
    public string? Text { get; init; }

    public Mf2Expression? Expression { get; init; }

    public Mf2Markup? Markup { get; init; }
}

internal sealed class Mf2Declaration
{
    public Mf2Declaration(string name, Mf2Expression expression, bool isInput)
    {
        Name = name;
        Expression = expression;
        IsInput = isInput;
    }

    public string Name { get; }

    public Mf2Expression Expression { get; }

    public bool IsInput { get; }
}

internal sealed class Mf2Variant
{
    public Mf2Variant(List<string?> keys, List<Mf2Part> pattern)
    {
        Keys = keys;
        Pattern = pattern;
    }

    /// <summary>The keys; null is the catch-all <c>*</c>.</summary>
    public List<string?> Keys { get; }

    public List<Mf2Part> Pattern { get; }
}

/// <summary>The syntax and data model of a MessageFormat 2 message (the CLDR 49 / MF2 final syntax), parsed and checked.</summary>
internal sealed class Mf2Message
{
    public List<Mf2Declaration> Declarations { get; } = [];

    public List<string> Selectors { get; } = [];

    public List<Mf2Variant> Variants { get; } = [];

    /// <summary>The single pattern of a message with no <c>.match</c>.</summary>
    public List<Mf2Part> Pattern { get; set; } = [];

    /// <summary>Parses and checks a message.</summary>
    /// <exception cref="Mf2Exception">The message has a syntax error or a data-model error.</exception>
    public static Mf2Message Parse(string source) => new Parser(source).ParseMessage();

    private sealed class Parser
    {
        private readonly string _s;
        private int _i;

        public Parser(string source) => _s = source;

        public Mf2Message ParseMessage()
        {
            var message = new Mf2Message();
            var start = _i;
            SkipOptionalWhitespace();
            if (Peek() == '.' || (Peek() == '{' && Peek(1) == '{'))
            {
                ParseComplex(message);
            }
            else
            {
                _i = start;
                message.Pattern = ParsePattern(topLevel: true);
                if (_i < _s.Length)
                {
                    throw Syntax("unexpected '" + _s[_i] + "'");
                }
            }

            Validate(message);
            return message;
        }

        private void ParseComplex(Mf2Message message)
        {
            var hasMatch = false;
            while (Peek() == '.')
            {
                var keyword = ReadKeyword();
                if (keyword == "input")
                {
                    SkipOptionalWhitespace();
                    var expression = ParseExpression();
                    if (expression.Operand?.Variable is not { } variable)
                    {
                        throw Syntax(".input needs a variable expression");
                    }

                    message.Declarations.Add(new Mf2Declaration(variable, expression, isInput: true));
                }
                else if (keyword == "local")
                {
                    RequireWhitespace();
                    if (Peek() != '$')
                    {
                        throw Syntax(".local needs a variable");
                    }

                    _i++;
                    var name = ReadName();
                    SkipOptionalWhitespace();
                    Expect('=');
                    SkipOptionalWhitespace();
                    message.Declarations.Add(new Mf2Declaration(name, ParseExpression(), isInput: false));
                }
                else if (keyword == "match")
                {
                    hasMatch = true;
                    break;
                }
                else
                {
                    throw Syntax("unsupported statement ." + keyword);
                }

                SkipOptionalWhitespace();
            }

            if (hasMatch)
            {
                var any = false;
                while (true)
                {
                    var before = _i;
                    SkipOptionalWhitespace();
                    if (Peek() != '$')
                    {
                        _i = before;
                        break;
                    }

                    if (_i == before)
                    {
                        throw Syntax("a selector needs whitespace before it");
                    }

                    _i++;
                    message.Selectors.Add(ReadName());
                    any = true;
                }

                if (!any)
                {
                    throw Syntax(".match needs a selector");
                }

                RequireWhitespace();
                while (true)
                {
                    var keys = new List<string?>();
                    while (true)
                    {
                        if (Peek() == '*')
                        {
                            _i++;
                            keys.Add(null);
                        }
                        else if (Peek() == '|' || IsLiteralChar(PeekRune()))
                        {
                            keys.Add(ParseLiteral().Value);
                        }
                        else
                        {
                            throw Syntax("a variant needs keys");
                        }

                        var before = _i;
                        SkipOptionalWhitespace();
                        if (Peek() == '{')
                        {
                            break;
                        }

                        if (_i == before)
                        {
                            throw Syntax("keys must be separated by whitespace");
                        }
                    }

                    message.Variants.Add(new Mf2Variant(keys, ParseQuotedPattern()));
                    SkipOptionalWhitespace();
                    if (_i >= _s.Length)
                    {
                        break;
                    }
                }
            }
            else
            {
                if (Peek() != '{' || Peek(1) != '{')
                {
                    throw Syntax("a complex message needs a quoted pattern or .match");
                }

                message.Pattern = ParseQuotedPattern();
                SkipOptionalWhitespace();
            }

            if (_i < _s.Length)
            {
                throw Syntax("unexpected '" + _s[_i] + "' after the message body");
            }
        }

        private List<Mf2Part> ParseQuotedPattern()
        {
            Expect('{');
            Expect('{');
            var pattern = ParsePattern(topLevel: false);
            Expect('}');
            Expect('}');
            return pattern;
        }

        private List<Mf2Part> ParsePattern(bool topLevel)
        {
            var parts = new List<Mf2Part>();
            var text = new StringBuilder();
            while (_i < _s.Length)
            {
                var c = _s[_i];
                if (c == '\\')
                {
                    _i++;
                    var e = Peek();
                    if (e != '\\' && e != '{' && e != '}' && e != '|')
                    {
                        throw Syntax("invalid escape");
                    }

                    text.Append(e);
                    _i++;
                }
                else if (c == '{')
                {
                    if (!topLevel && Peek(1) == '{')
                    {
                        throw Syntax("a pattern cannot contain {{");
                    }

                    if (text.Length > 0)
                    {
                        parts.Add(new Mf2Part { Text = text.ToString() });
                        text.Clear();
                    }

                    parts.Add(ParsePlaceholder());
                }
                else if (c == '}')
                {
                    if (topLevel)
                    {
                        throw Syntax("unexpected '}'");
                    }

                    break;
                }
                else if (char.IsSurrogate(c) && !(char.IsHighSurrogate(c) && _i + 1 < _s.Length && char.IsLowSurrogate(_s[_i + 1])) && !char.IsLowSurrogate(c))
                {
                    throw Syntax("lone surrogate");
                }
                else if (c == '\0')
                {
                    throw Syntax("NUL is not allowed");
                }
                else
                {
                    text.Append(c);
                    _i++;
                }
            }

            if (text.Length > 0)
            {
                parts.Add(new Mf2Part { Text = text.ToString() });
            }

            return parts;
        }

        private Mf2Part ParsePlaceholder()
        {
            var save = _i;
            Expect('{');
            SkipOptionalWhitespace();
            if (Peek() == '#' || Peek() == '/')
            {
                var close = Peek() == '/';
                _i++;
                var name = ReadIdentifier();
                var options = ParseOptionsAndAttributes();
                var standalone = false;
                if (Peek() == '/')
                {
                    if (close)
                    {
                        throw Syntax("a closing markup cannot be standalone");
                    }

                    standalone = true;
                    _i++;
                    SkipOptionalWhitespace();
                }

                Expect('}');
                return new Mf2Part { Markup = new Mf2Markup(close ? Mf2MarkupKind.Close : (standalone ? Mf2MarkupKind.Standalone : Mf2MarkupKind.Open), name, options) };
            }

            _i = save;
            return new Mf2Part { Expression = ParseExpression() };
        }

        /// <summary>expression = "{" o (operand [s function] | function) *(s attribute) o "}".</summary>
        private Mf2Expression ParseExpression()
        {
            Expect('{');
            SkipOptionalWhitespace();
            Mf2Operand? operand = null;
            Mf2Function? function = null;
            if (Peek() == ':')
            {
                function = ParseFunction();
            }
            else
            {
                operand = ParseOperand();
                var before = _i;
                SkipOptionalWhitespace();
                if (Peek() == ':')
                {
                    if (_i == before)
                    {
                        throw Syntax("a function needs whitespace before it");
                    }

                    function = ParseFunction();
                }
                else
                {
                    _i = before;
                }
            }

            ParseAttributes();
            SkipOptionalWhitespace();
            Expect('}');
            return new Mf2Expression(operand, function);
        }

        private Mf2Operand ParseOperand()
        {
            if (Peek() == '$')
            {
                _i++;
                return new Mf2Operand(null, ReadName());
            }

            return new Mf2Operand(ParseLiteral(), null);
        }

        private Mf2Function ParseFunction()
        {
            Expect(':');
            var name = ReadIdentifier();
            var options = new List<Mf2Option>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            while (true)
            {
                var before = _i;
                SkipOptionalWhitespace();
                if (_i == before || !IsNameStart(PeekRune()))
                {
                    _i = before;
                    break;
                }

                var option = ParseOption();
                if (!names.Add(option.Name))
                {
                    throw new Mf2Exception("duplicate-option-name", option.Name);
                }

                options.Add(option);
            }

            return new Mf2Function(name, options);
        }

        private List<Mf2Option> ParseOptionsAndAttributes()
        {
            var options = new List<Mf2Option>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            while (true)
            {
                var before = _i;
                SkipOptionalWhitespace();
                if (_i == before || !IsNameStart(PeekRune()))
                {
                    _i = before;
                    break;
                }

                var option = ParseOption();
                if (!names.Add(option.Name))
                {
                    throw new Mf2Exception("duplicate-option-name", option.Name);
                }

                options.Add(option);
            }

            ParseAttributes();
            SkipOptionalWhitespace();
            return options;
        }

        private Mf2Option ParseOption()
        {
            var name = ReadIdentifier();
            SkipOptionalWhitespace();
            Expect('=');
            SkipOptionalWhitespace();
            return new Mf2Option(name, ParseOperand());
        }

        private void ParseAttributes()
        {
            while (true)
            {
                var before = _i;
                SkipOptionalWhitespace();
                if (Peek() != '@' || _i == before)
                {
                    _i = before;
                    return;
                }

                _i++;
                ReadIdentifier();
                var afterName = _i;
                SkipOptionalWhitespace();
                if (Peek() == '=')
                {
                    _i++;
                    SkipOptionalWhitespace();
                    ParseLiteral();
                }
                else
                {
                    _i = afterName;
                }
            }
        }

        private Mf2Literal ParseLiteral()
        {
            if (Peek() == '|')
            {
                _i++;
                var text = new StringBuilder();
                while (true)
                {
                    if (_i >= _s.Length)
                    {
                        throw Syntax("unterminated quoted literal");
                    }

                    var c = _s[_i];
                    if (c == '|')
                    {
                        _i++;
                        break;
                    }

                    if (c == '\\')
                    {
                        _i++;
                        var e = Peek();
                        if (e != '\\' && e != '{' && e != '}' && e != '|')
                        {
                            throw Syntax("invalid escape");
                        }

                        text.Append(e);
                        _i++;
                    }
                    else
                    {
                        text.Append(c);
                        _i++;
                    }
                }

                return new Mf2Literal(text.ToString());
            }

            var start = _i;
            while (_i < _s.Length && IsLiteralChar(PeekRune()))
            {
                _i += char.IsHighSurrogate(_s[_i]) && _i + 1 < _s.Length && char.IsLowSurrogate(_s[_i + 1]) ? 2 : 1;
            }

            if (_i == start)
            {
                throw Syntax("a literal is expected");
            }

            return new Mf2Literal(_s.Substring(start, _i - start));
        }

        private string ReadKeyword()
        {
            Expect('.');
            var start = _i;
            while (_i < _s.Length && _s[_i] >= 'a' && _s[_i] <= 'z')
            {
                _i++;
            }

            return _s.Substring(start, _i - start);
        }

        private string ReadIdentifier()
        {
            var name = ReadName();
            if (Peek() == ':')
            {
                _i++;
                name += ":" + ReadName();
            }

            return name;
        }

        private string ReadName()
        {
            SkipBidi();
            var start = _i;
            if (!IsNameStart(PeekRune()))
            {
                throw Syntax("a name is expected");
            }

            _i += char.IsHighSurrogate(_s[_i]) ? 2 : 1;
            while (_i < _s.Length && IsNameChar(PeekRune()))
            {
                _i += char.IsHighSurrogate(_s[_i]) ? 2 : 1;
            }

            var name = Nfc.Normalize(_s.Substring(start, _i - start));
            SkipBidi();
            return name;
        }

        private void SkipBidi()
        {
            while (_i < _s.Length && IsBidi(_s[_i]))
            {
                _i++;
            }
        }

        private void SkipOptionalWhitespace()
        {
            while (_i < _s.Length && (IsWhitespace(_s[_i]) || IsBidi(_s[_i])))
            {
                _i++;
            }
        }

        private void RequireWhitespace()
        {
            var start = _i;
            var real = false;
            while (_i < _s.Length && (IsWhitespace(_s[_i]) || IsBidi(_s[_i])))
            {
                real |= IsWhitespace(_s[_i]);
                _i++;
            }

            if (!real)
            {
                _i = start;
                throw Syntax("whitespace is required");
            }
        }

        private void Expect(char c)
        {
            if (Peek() != c)
            {
                throw Syntax("expected '" + c + "'");
            }

            _i++;
        }

        private char Peek(int ahead = 0) => _i + ahead < _s.Length ? _s[_i + ahead] : '\0';

        private int PeekRune()
        {
            if (_i >= _s.Length)
            {
                return -1;
            }

            return char.IsHighSurrogate(_s[_i]) && _i + 1 < _s.Length && char.IsLowSurrogate(_s[_i + 1]) ? char.ConvertToUtf32(_s[_i], _s[_i + 1]) : _s[_i];
        }

        private static bool IsWhitespace(char c) => c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '　';

        private static bool IsBidi(char c) => c == '؜' || c == '‎' || c == '‏' || (c >= '⁦' && c <= '⁩');

        private static bool IsNameStart(int c) =>
            c >= 0 && ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_' || (c >= 0xC0 && c <= 0xD6) || (c >= 0xD8 && c <= 0xF6) || (c >= 0xF8 && c <= 0x2FF)
            || (c >= 0x370 && c <= 0x37D) || (c >= 0x37F && c <= 0x61B) || (c >= 0x61D && c <= 0x1FFF) || c == 0x200C || c == 0x200D || (c >= 0x2070 && c <= 0x218F)
            || (c >= 0x2C00 && c <= 0x2FEF) || (c >= 0x3001 && c <= 0xD7FF) || (c >= 0xF900 && c <= 0xFDCF) || (c >= 0xFDF0 && c <= 0xFFFC) || (c >= 0x10000 && c <= 0xEFFFF));

        private static bool IsNameChar(int c) =>
            IsNameStart(c) || (c >= '0' && c <= '9') || c == '-' || c == '.' || c == 0xB7 || (c >= 0x300 && c <= 0x36F) || c == 0x203F || c == 0x2040;

        /// <summary>The characters of an unquoted literal: name characters and the content characters that are not the syntax of an expression.</summary>
        private static bool IsLiteralChar(int c) =>
            c > 0x20 && c != '\\' && c != '{' && c != '|' && c != '}' && c != '$' && c != '#' && c != '/' && c != ':' && c != '=' && c != '*' && c != '@'
            && c != '^' && c != '!' && c != '%' && c != '<' && c != '>' && c != '?' && c != '~' && c != '&'
            && !(c >= 0xD800 && c <= 0xDFFF) && !(c >= 0xFDD0 && c <= 0xFDEF) && (c & 0xFFFE) != 0xFFFE
            && !IsWhitespace((char)Math.Min(c, 0xFFFF)) && !IsBidi((char)Math.Min(c, 0xFFFF)) && c != 0x7F;

        private Mf2Exception Syntax(string detail) => new("syntax-error", detail + " at " + _i);
    }

    private static void Validate(Mf2Message message)
    {
        var declared = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < message.Declarations.Count; index++)
        {
            if (declared.ContainsKey(message.Declarations[index].Name))
            {
                throw new Mf2Exception("duplicate-declaration", message.Declarations[index].Name);
            }

            declared.Add(message.Declarations[index].Name, index);
        }

        for (var index = 0; index < message.Declarations.Count; index++)
        {
            var declaration = message.Declarations[index];
            foreach (var (reference, isOperand) in References(declaration.Expression))
            {
                // A declaration may only use variables declared before it; .input names its own operand, which is the external value.
                var ownOperand = declaration.IsInput && isOperand && reference == declaration.Name;
                if (declared.TryGetValue(reference, out var at) && !ownOperand && at >= index)
                {
                    throw new Mf2Exception("duplicate-declaration", reference);
                }
            }
        }

        if (message.Selectors.Count == 0)
        {
            return;
        }

        foreach (var selector in message.Selectors)
        {
            if (!IsAnnotated(message, selector, declared, 0))
            {
                throw new Mf2Exception("missing-selector-annotation", selector);
            }
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var hasFallback = false;
        foreach (var variant in message.Variants)
        {
            if (variant.Keys.Count != message.Selectors.Count)
            {
                throw new Mf2Exception("variant-key-mismatch", string.Join(" ", variant.Keys));
            }

            var allStar = true;
            var signature = new StringBuilder();
            foreach (var key in variant.Keys)
            {
                if (key is null)
                {
                    signature.Append("*\u0001");
                }
                else
                {
                    allStar = false;
                    signature.Append('L').Append(Nfc.Normalize(key)).Append('\u0001');
                }
            }

            hasFallback |= allStar;
            if (!seen.Add(signature.ToString()))
            {
                throw new Mf2Exception("duplicate-variant", signature.ToString());
            }
        }

        if (!hasFallback)
        {
            throw new Mf2Exception("missing-fallback-variant", "no variant has only * keys");
        }
    }

    private static IEnumerable<(string Name, bool IsOperand)> References(Mf2Expression expression)
    {
        if (expression.Operand?.Variable is { } variable)
        {
            yield return (variable, true);
        }

        if (expression.Function is { } function)
        {
            foreach (var option in function.Options)
            {
                if (option.Value.Variable is { } v)
                {
                    yield return (v, false);
                }
            }
        }
    }

    private static bool IsAnnotated(Mf2Message message, string name, Dictionary<string, int> declared, int depth)
    {
        if (!declared.TryGetValue(name, out var index) || depth > 64)
        {
            return false;
        }

        var expression = message.Declarations[index].Expression;
        if (expression.Function is not null)
        {
            return true;
        }

        return expression.Operand?.Variable is { } operand && !(message.Declarations[index].IsInput && operand == name) && IsAnnotated(message, operand, declared, depth + 1);
    }
}

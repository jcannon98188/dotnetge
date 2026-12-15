using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

namespace DotNetGE.Tools.Bindgen;

/// <summary>The C integer type of a constant, which decides the C# type it is written as.</summary>
internal enum IntKind
{
    Int,
    UInt,
    Long,
    ULong,
}

/// <summary>An evaluated integer constant and its C type.</summary>
internal readonly record struct CValue(BigInteger Value, IntKind Kind)
{
    public string CSharpType => Kind switch
    {
        IntKind.Int => "int",
        IntKind.UInt => "uint",
        IntKind.Long => "long",
        _ => "ulong",
    };

    /// <summary>The value as a C# literal: decimal for signed types, fixed-width hexadecimal for unsigned ones.</summary>
    public string Literal => Kind switch
    {
        IntKind.Int or IntKind.Long => Value.ToString(CultureInfo.InvariantCulture),
        IntKind.UInt => "0x" + ((uint)Value).ToString("X8", CultureInfo.InvariantCulture),
        _ => "0x" + ((ulong)Value).ToString("X16", CultureInfo.InvariantCulture),
    };
}

/// <summary>Evaluates the integer constant expressions the SDL headers use for enum values and <c>#define</c> constants.</summary>
internal sealed class ConstEvaluator
{
    private readonly Func<string, CValue> _lookup;
    private List<Token> _tokens = [];
    private int _at;

    public ConstEvaluator(Func<string, CValue> lookup) => _lookup = lookup;

    public CValue Evaluate(IReadOnlyList<Token> tokens)
    {
        _tokens = [.. tokens];
        _at = 0;
        var value = Conditional();
        if (_at != _tokens.Count)
        {
            throw new BindgenException($"Cannot evaluate '{string.Join(' ', tokens)}': unexpected '{_tokens[_at]}'.");
        }

        return value;
    }

    private Token? Peek => _at < _tokens.Count ? _tokens[_at] : null;

    private bool Take(string text)
    {
        if (Peek is { } token && token.Is(text))
        {
            _at++;
            return true;
        }

        return false;
    }

    private CValue Conditional()
    {
        var condition = Binary(0);
        if (!Take("?"))
        {
            return condition;
        }

        var whenTrue = Conditional();
        if (!Take(":"))
        {
            throw new BindgenException("A '?' without its ':' in a constant expression.");
        }

        var whenFalse = Conditional();
        return condition.Value != 0 ? whenTrue : whenFalse;
    }

    private static readonly string[][] Levels =
    [
        ["||"],
        ["&&"],
        ["|"],
        ["^"],
        ["&"],
        ["==", "!="],
        ["<", ">", "<=", ">="],
        ["<<", ">>"],
        ["+", "-"],
        ["*", "/", "%"],
    ];

    private CValue Binary(int level)
    {
        if (level == Levels.Length)
        {
            return Unary();
        }

        var left = Binary(level + 1);
        while (Peek is { } token && Array.IndexOf(Levels[level], token.Text) >= 0 && token.Kind == TokenKind.Punct)
        {
            _at++;
            var right = Binary(level + 1);
            left = Apply(token.Text, left, right);
        }

        return left;
    }

    private static CValue Apply(string op, CValue left, CValue right)
    {
        var kind = op is "<<" or ">>" ? left.Kind : (IntKind)Math.Max((int)left.Kind, (int)right.Kind);
        BigInteger value;
        switch (op)
        {
            case "||": return new CValue(left.Value != 0 || right.Value != 0 ? 1 : 0, IntKind.Int);
            case "&&": return new CValue(left.Value != 0 && right.Value != 0 ? 1 : 0, IntKind.Int);
            case "==": return new CValue(left.Value == right.Value ? 1 : 0, IntKind.Int);
            case "!=": return new CValue(left.Value != right.Value ? 1 : 0, IntKind.Int);
            case "<": return new CValue(left.Value < right.Value ? 1 : 0, IntKind.Int);
            case ">": return new CValue(left.Value > right.Value ? 1 : 0, IntKind.Int);
            case "<=": return new CValue(left.Value <= right.Value ? 1 : 0, IntKind.Int);
            case ">=": return new CValue(left.Value >= right.Value ? 1 : 0, IntKind.Int);
            case "|": value = left.Value | right.Value; break;
            case "^": value = left.Value ^ right.Value; break;
            case "&": value = left.Value & right.Value; break;
            case "<<": value = left.Value << (int)right.Value; break;
            case ">>": value = left.Value >> (int)right.Value; break;
            case "+": value = left.Value + right.Value; break;
            case "-": value = left.Value - right.Value; break;
            case "*": value = left.Value * right.Value; break;
            case "/": value = right.Value == 0 ? throw new BindgenException("Division by zero in a constant expression.") : left.Value / right.Value; break;
            default: value = right.Value == 0 ? throw new BindgenException("Division by zero in a constant expression.") : left.Value % right.Value; break;
        }

        return Wrap(value, kind);
    }

    private CValue Unary()
    {
        if (Take("-"))
        {
            var operand = Unary();
            return Wrap(-operand.Value, operand.Kind);
        }

        if (Take("+"))
        {
            return Unary();
        }

        if (Take("~"))
        {
            var operand = Unary();
            return Wrap(~operand.Value, operand.Kind);
        }

        if (Take("!"))
        {
            return new CValue(Unary().Value == 0 ? 1 : 0, IntKind.Int);
        }

        return Primary();
    }

    private CValue Primary()
    {
        if (Peek is not { } token)
        {
            throw new BindgenException("A constant expression ends too soon.");
        }

        _at++;
        if (token.Is("("))
        {
            var inner = Conditional();
            if (!Take(")"))
            {
                throw new BindgenException("A '(' without its ')' in a constant expression.");
            }

            return inner;
        }

        if (token.Kind == TokenKind.Number)
        {
            return Literal(token.Text);
        }

        if (token.Kind == TokenKind.Identifier)
        {
            if (token.Text == "sizeof")
            {
                // Only sizeof(void *) is needed (the padding of SDL_Event): the generator targets 64-bit platforms.
                if (Take("(") && Take("void") && Take("*") && Take(")"))
                {
                    return new CValue(8, IntKind.ULong);
                }

                throw new BindgenException("Only sizeof(void *) is supported in a constant expression.");
            }

            if (token.Text == "SDL_UINT64_C" && Take("("))
            {
                var inner = Conditional();
                if (!Take(")"))
                {
                    throw new BindgenException("SDL_UINT64_C without its ')'.");
                }

                return new CValue(inner.Value, IntKind.ULong);
            }

            if (Peek is { } next && next.Is("("))
            {
                throw new BindgenException($"The function-like macro '{token.Text}' cannot be evaluated.");
            }

            return _lookup(token.Text);
        }

        throw new BindgenException($"Cannot evaluate '{token.Text}' in a constant expression.");
    }

    private static CValue Literal(string text)
    {
        var end = text.Length;
        var unsigned = false;
        var longs = 0;
        while (end > 0 && text[end - 1] is 'u' or 'U' or 'l' or 'L')
        {
            if (text[end - 1] is 'u' or 'U')
            {
                unsigned = true;
            }
            else
            {
                longs++;
            }

            end--;
        }

        var digits = text[..end];
        var hex = digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        if (!hex && (digits.Contains('.', StringComparison.Ordinal) || digits.Contains('e', StringComparison.OrdinalIgnoreCase)))
        {
            throw new BindgenException($"The floating-point literal '{text}' is not supported in a constant expression.");
        }

        var value = hex ? BigInteger.Parse("0" + digits[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture) : BigInteger.Parse(digits, CultureInfo.InvariantCulture);
        IntKind kind;
        if (longs > 0)
        {
            kind = unsigned || value > long.MaxValue ? IntKind.ULong : IntKind.Long;
        }
        else if (unsigned)
        {
            kind = value <= uint.MaxValue ? IntKind.UInt : IntKind.ULong;
        }
        else if (value <= int.MaxValue)
        {
            kind = IntKind.Int;
        }
        else if (hex && value <= uint.MaxValue)
        {
            kind = IntKind.UInt;
        }
        else
        {
            kind = value <= long.MaxValue ? IntKind.Long : IntKind.ULong;
        }

        return new CValue(value, kind);
    }

    private static CValue Wrap(BigInteger value, IntKind kind)
    {
        var bits = kind is IntKind.Int or IntKind.UInt ? 32 : 64;
        var modulus = BigInteger.One << bits;
        var wrapped = ((value % modulus) + modulus) % modulus;
        if (kind is IntKind.Int or IntKind.Long && wrapped >= modulus >> 1)
        {
            wrapped -= modulus;
        }

        return new CValue(wrapped, kind);
    }
}

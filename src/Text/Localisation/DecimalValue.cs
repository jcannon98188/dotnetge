using System;
using System.Globalization;
using System.Text;

namespace DotNetGE.Text.Localisation;

/// <summary>
/// An exact decimal number as a sign, a string of digits and a count of fraction digits, so rounding and the plural operands (CLDR n, i, v, w, f, t) never
/// pass through binary floating point. <c>1.50</c> is digits <c>150</c> with scale 2: trailing zeros are kept because they change the plural category.
/// </summary>
internal readonly struct DecimalValue
{
    private DecimalValue(bool negative, string digits, int scale)
    {
        Negative = negative;
        Digits = digits;
        Scale = scale;
    }

    /// <summary>True for a negative number (and for -0, which keeps its sign).</summary>
    public bool Negative { get; }

    /// <summary>The digits of the coefficient with no leading zeros ("0" for zero).</summary>
    public string Digits { get; }

    /// <summary>How many of the digits are fraction digits.</summary>
    public int Scale { get; }

    /// <summary>The integer-part digits ("0" when there are none).</summary>
    public string IntegerDigits => Digits.Length > Scale ? Digits.Substring(0, Digits.Length - Scale) : "0";

    /// <summary>The fraction digits, with every trailing zero.</summary>
    public string FractionDigits => Scale == 0 ? string.Empty : (Digits.Length >= Scale ? Digits.Substring(Digits.Length - Scale) : new string('0', Scale - Digits.Length) + Digits);

    /// <summary>True when the coefficient is zero.</summary>
    public bool IsZero => Digits == "0";

    /// <summary>Reads the MessageFormat 2 number-literal grammar (<c>-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)?</c>) exactly; anything else is not a number.</summary>
    public static bool TryParseLiteral(string text, out DecimalValue value) => TryParse(text, strict: true, out value);

    /// <summary>Reads the CLDR sample notation too: leading zeros are fine and <c>c</c> is a compact exponent like <c>e</c>.</summary>
    public static bool TryParseSample(string text, out DecimalValue value, out int compactExponent)
    {
        compactExponent = 0;
        var c = text.IndexOf('c');
        if (c >= 0)
        {
            if (!int.TryParse(text.AsSpan(c + 1), NumberStyles.None, CultureInfo.InvariantCulture, out compactExponent))
            {
                value = default;
                return false;
            }

            text = text.Substring(0, c) + "e" + compactExponent.ToString(CultureInfo.InvariantCulture);
        }

        return TryParse(text, strict: false, out value);
    }

    /// <summary>The shortest round-trip decimal of a double (NaN and the infinities are not numbers).</summary>
    public static bool TryFromDouble(double number, out DecimalValue value)
    {
        if (double.IsNaN(number) || double.IsInfinity(number))
        {
            value = default;
            return false;
        }

        return TryParse(number.ToString("R", CultureInfo.InvariantCulture), strict: false, out value);
    }

    /// <summary>A whole number.</summary>
    public static DecimalValue FromInt64(long number)
    {
        TryParse(number.ToString(CultureInfo.InvariantCulture), strict: false, out var value);
        return value;
    }

    /// <summary>The value times 10 to the <paramref name="power"/> (a negative power moves the point left), keeping the digit count.</summary>
    public DecimalValue ScaleByPowerOfTen(int power)
    {
        var scale = Scale - power;
        if (scale >= 0)
        {
            return new DecimalValue(Negative, Digits, scale);
        }

        return new DecimalValue(Negative, Digits == "0" ? "0" : Digits + new string('0', -scale), 0);
    }

    /// <summary>The same number with its sign removed.</summary>
    public DecimalValue Abs() => new(false, Digits, Scale);

    /// <summary>The same number negated.</summary>
    public DecimalValue Negated() => new(!Negative, Digits, Scale);

    /// <summary>Rounds half-even to at most <paramref name="maxFraction"/> fraction digits (the ICU default, which the CLDR decimal test data follows).</summary>
    public DecimalValue RoundHalfEven(int maxFraction)
    {
        if (Scale <= maxFraction)
        {
            return this;
        }

        var drop = Scale - maxFraction;
        var padded = Digits.Length <= drop ? new string('0', drop - Digits.Length + 1) + Digits : Digits;
        var keep = padded.Length - drop;
        var kept = padded.Substring(0, keep);
        var dropped = padded.Substring(keep);
        var cmp = dropped[0] > '5' || (dropped[0] == '5' && dropped.AsSpan(1).IndexOfAnyExcept('0') >= 0) ? 1 : (dropped[0] == '5' ? 0 : -1);
        var up = cmp > 0 || (cmp == 0 && ((kept[kept.Length - 1] - '0') & 1) == 1);
        if (up)
        {
            kept = Increment(kept);
        }

        return new DecimalValue(Negative, Strip(kept), maxFraction);
    }

    /// <summary>Drops the fraction beyond the integer part (rounding toward zero).</summary>
    public DecimalValue Truncate()
    {
        if (Scale == 0)
        {
            return this;
        }

        var keep = Digits.Length - Scale;
        return new DecimalValue(Negative, keep <= 0 ? "0" : Strip(Digits.Substring(0, keep)), 0);
    }

    /// <summary>Appends zeros so there are at least <paramref name="minFraction"/> fraction digits.</summary>
    public DecimalValue PadFraction(int minFraction) =>
        Scale >= minFraction ? this : new DecimalValue(Negative, Digits == "0" ? "0" : Digits + new string('0', minFraction - Scale), minFraction);

    /// <summary>Drops trailing fraction zeros down to <paramref name="minFraction"/> digits.</summary>
    public DecimalValue TrimFraction(int minFraction)
    {
        if (Digits == "0")
        {
            return new DecimalValue(Negative, "0", Math.Min(Scale, minFraction));
        }

        var digits = Digits;
        var scale = Scale;
        while (scale > minFraction && digits[digits.Length - 1] == '0')
        {
            digits = digits.Substring(0, digits.Length - 1);
            scale--;
        }

        return new DecimalValue(Negative, digits, scale);
    }

    /// <summary>The value with leading integer zeros added up to <paramref name="minInteger"/> digits, as text without a sign or grouping.</summary>
    public string ToPlainString()
    {
        var integer = IntegerDigits;
        var fraction = FractionDigits;
        return (Negative ? "-" : string.Empty) + integer + (fraction.Length > 0 ? "." + fraction : string.Empty);
    }

    /// <inheritdoc />
    public override string ToString() => ToPlainString();

    private static bool TryParse(string text, bool strict, out DecimalValue value)
    {
        value = default;
        var i = 0;
        var negative = false;
        if (i < text.Length && text[i] == '-')
        {
            negative = true;
            i++;
        }

        var start = i;
        while (i < text.Length && text[i] >= '0' && text[i] <= '9')
        {
            i++;
        }

        var integer = text.Substring(start, i - start);
        if (integer.Length == 0 || (strict && integer.Length > 1 && integer[0] == '0'))
        {
            return false;
        }

        var fraction = string.Empty;
        if (i < text.Length && text[i] == '.')
        {
            i++;
            var f = i;
            while (i < text.Length && text[i] >= '0' && text[i] <= '9')
            {
                i++;
            }

            fraction = text.Substring(f, i - f);
            if (fraction.Length == 0)
            {
                return false;
            }
        }

        var exponent = 0;
        if (i < text.Length && (text[i] == 'e' || text[i] == 'E'))
        {
            i++;
            var e = i;
            if (i < text.Length && (text[i] == '+' || text[i] == '-'))
            {
                i++;
            }

            var d = i;
            while (i < text.Length && text[i] >= '0' && text[i] <= '9')
            {
                i++;
            }

            if (i == d || !int.TryParse(text.AsSpan(e, i - e), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out exponent) || Math.Abs(exponent) > 400)
            {
                return false;
            }
        }

        if (i != text.Length)
        {
            return false;
        }

        var digits = Strip(integer + fraction);
        var scale = fraction.Length - exponent;
        if (scale < 0)
        {
            digits = digits == "0" ? "0" : digits + new string('0', -scale);
            scale = 0;
        }

        value = new DecimalValue(negative, digits, scale);
        return true;
    }

    private static string Strip(string digits)
    {
        var n = 0;
        while (n < digits.Length - 1 && digits[n] == '0')
        {
            n++;
        }

        return n == 0 ? digits : digits.Substring(n);
    }

    private static string Increment(string digits)
    {
        var chars = digits.ToCharArray();
        for (var i = chars.Length - 1; i >= 0; i--)
        {
            if (chars[i] == '9')
            {
                chars[i] = '0';
                continue;
            }

            chars[i]++;
            return new string(chars);
        }

        return new StringBuilder("1").Append(chars).ToString();
    }
}

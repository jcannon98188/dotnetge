using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DotNetGE.Text.Localisation;

/// <summary>A markup pair or standalone markup of a formatted message: the name, the UTF-16 range it covers in the output and its options.</summary>
internal sealed class Mf2MarkupSpan
{
    public Mf2MarkupSpan(string name, int start, int end, Dictionary<string, string> options)
    {
        Name = name;
        Start = start;
        End = end;
        Options = options;
    }

    public string Name { get; }

    public int Start { get; set; }

    public int End { get; set; }

    public Dictionary<string, string> Options { get; }
}

/// <summary>What formatting a message produced: the text, the markup ranges and the MF2 errors that were reported (the text is still the best-effort result).</summary>
internal sealed class Mf2Result
{
    public Mf2Result(string text, List<Mf2MarkupSpan> markup, List<string> errors)
    {
        Text = text;
        Markup = markup;
        Errors = errors;
    }

    public string Text { get; }

    public List<Mf2MarkupSpan> Markup { get; }

    public List<string> Errors { get; }
}

/// <summary>
/// Formats a parsed <see cref="Mf2Message"/> for a locale (ADR 0024: the MessageFormat 2 subset). Functions: <c>:string</c>, <c>:number</c> and <c>:integer</c> (plural,
/// ordinal and exact selection, fraction and integer digit options, grouping, percent), and the <c>:test:select</c>, <c>:test:format</c> and <c>:test:function</c>
/// functions of the MF2 conformance suite. Date and time functions are not part of the V1 subset: a message that uses one reports <c>unknown-function</c> and shows
/// the fallback. Errors never throw: the result carries them and the text degrades to fallback values.
/// </summary>
internal sealed class Mf2Formatter
{
    private enum Kind
    {
        Fallback,
        String,
        Number,
    }

    private enum SelectMode
    {
        Plural,
        Ordinal,
        Exact,
    }

    private sealed class Value
    {
        public Kind Kind;
        public string Text = string.Empty;
        public string FallbackText = string.Empty;
        public DecimalValue Number;
        public string Function = string.Empty;
        public int MinInteger = 1;
        public int MinFraction;
        public int MaxFraction = NumberFormatter.DefaultMaxFraction;
        public bool Grouping = true;
        public bool Percent;
        public SelectMode Select = SelectMode.Plural;
        public bool SelectLocked;
        public bool SelectorBroken;
        public int DecimalPlaces;
        public string Fails = "never";

        public Value Copy() => (Value)MemberwiseClone();
    }

    private readonly Mf2Message _message;
    private readonly string _locale;
    private readonly IReadOnlyDictionary<string, object?> _args;
    private readonly Dictionary<string, Value> _vars = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Mf2Declaration> _declarations = new(StringComparer.Ordinal);
    private readonly List<string> _errors = [];

    private Mf2Formatter(Mf2Message message, string locale, IReadOnlyDictionary<string, object?> args)
    {
        foreach (var declaration in message.Declarations)
        {
            _declarations[declaration.Name] = declaration;
        }

        _message = message;
        _locale = locale;

        // Variable names are compared as if normalised to NFC (MF2 syntax: names), and the parser has normalised those in the message.
        var normalised = new Dictionary<string, object?>(args.Count, StringComparer.Ordinal);
        foreach (var (name, value) in args)
        {
            normalised[Nfc.Normalize(name)] = value;
        }

        _args = normalised;
    }

    /// <summary>Formats <paramref name="message"/>; arguments may be strings, integers, doubles, decimals and <see cref="DecimalValue"/>.</summary>
    public static Mf2Result Format(Mf2Message message, string locale, IReadOnlyDictionary<string, object?> args) => new Mf2Formatter(message, locale, args).Run();

    private Mf2Result Run()
    {
        var pattern = _message.Selectors.Count == 0 ? _message.Pattern : SelectVariant().Pattern;
        var text = new StringBuilder();
        var markup = new List<Mf2MarkupSpan>();
        var open = new List<Mf2MarkupSpan>();
        foreach (var part in pattern)
        {
            if (part.Text is { } literal)
            {
                text.Append(literal);
            }
            else if (part.Expression is { } expression)
            {
                text.Append(Render(Resolve(expression)));
            }
            else if (part.Markup is { } m)
            {
                var options = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var option in m.Options)
                {
                    if (OptionText(option.Value) is { } value)
                    {
                        options[option.Name] = value;
                    }
                }

                if (m.Kind == Mf2MarkupKind.Open)
                {
                    var span = new Mf2MarkupSpan(m.Name, text.Length, -1, options);
                    open.Add(span);
                    markup.Add(span);
                }
                else if (m.Kind == Mf2MarkupKind.Standalone)
                {
                    markup.Add(new Mf2MarkupSpan(m.Name, text.Length, text.Length, options));
                }
                else
                {
                    for (var i = open.Count - 1; i >= 0; i--)
                    {
                        if (open[i].Name == m.Name)
                        {
                            open[i].End = text.Length;
                            open.RemoveAt(i);
                            break;
                        }
                    }
                }
            }
        }

        foreach (var unclosed in open)
        {
            unclosed.End = text.Length;
        }

        return new Mf2Result(text.ToString(), markup, _errors);
    }

    private Mf2Variant SelectVariant()
    {
        var count = _message.Selectors.Count;
        var values = new Value?[count];
        for (var i = 0; i < count; i++)
        {
            var name = _message.Selectors[i];
            var value = Variable(name, "{$" + name + "}", null);
            if (value.Kind == Kind.Fallback || value.Function.Length == 0 || value.SelectorBroken || (value.Fails is "select" or "always") || value.Function == "test:format")
            {
                _errors.Add("bad-selector");
            }
            else
            {
                values[i] = value;
            }
        }

        Mf2Variant? best = null;
        int[]? bestRank = null;
        foreach (var variant in _message.Variants)
        {
            var rank = new int[count];
            var matches = true;
            for (var i = 0; i < count && matches; i++)
            {
                var key = variant.Keys[i];
                if (key is null)
                {
                    rank[i] = int.MaxValue;
                }
                else if (values[i] is { } value && Rank(value, key) is { } r)
                {
                    rank[i] = r;
                }
                else
                {
                    matches = false;
                }
            }

            if (!matches)
            {
                continue;
            }

            if (bestRank is null || Compare(rank, bestRank) < 0)
            {
                best = variant;
                bestRank = rank;
            }
        }

        return best ?? _message.Variants[0];
    }

    private static int Compare(int[] a, int[] b)
    {
        for (var i = 0; i < a.Length; i++)
        {
            if (a[i] != b[i])
            {
                return a[i].CompareTo(b[i]);
            }
        }

        return 0;
    }

    /// <summary>How well a literal key matches a selector value: 0 is exact, 1 a plural category; null is no match.</summary>
    private int? Rank(Value value, string key)
    {
        if (value.Kind == Kind.String)
        {
            return string.Equals(Nfc.Normalize(value.Text), Nfc.Normalize(key), StringComparison.Ordinal) ? 0 : null;
        }

        if (value.Function.StartsWith("test:", StringComparison.Ordinal))
        {
            var one = value.Number.TrimFraction(0);
            if (one.Digits != "1" || one.Negative)
            {
                return null;
            }

            return key == (value.DecimalPlaces == 1 ? "1.0" : "1") ? 0 : null;
        }

        var number = Rounded(value);
        if (DecimalValue.TryParseLiteral(key, out var parsed))
        {
            return SameNumber(number, parsed) ? 0 : null;
        }

        if (value.Select == SelectMode.Exact)
        {
            return null;
        }

        var category = PluralRules.Select(_locale, value.Select == SelectMode.Ordinal, PluralOperands.Of(number, 0));
        return key == PluralRules.Name(category) ? 1 : null;
    }

    private static bool SameNumber(DecimalValue a, DecimalValue b)
    {
        var x = a.TrimFraction(0);
        var y = b.TrimFraction(0);
        return x.Digits == y.Digits && x.Scale == y.Scale && (x.Negative == y.Negative || x.IsZero);
    }

    private static DecimalValue Rounded(Value value) =>
        (value.Function == "integer" ? value.Number.Truncate() : value.Number).RoundHalfEven(value.MaxFraction).TrimFraction(value.MinFraction).PadFraction(value.MinFraction);

    private string Render(Value value)
    {
        switch (value.Kind)
        {
            case Kind.String:
            case Kind.Fallback:
                return value.Text;
            default:
                if (value.Function.StartsWith("test:", StringComparison.Ordinal))
                {
                    if (value.Fails is "format" or "always")
                    {
                        _errors.Add("bad-option");
                        return value.FallbackText;
                    }

                    return value.Number.RoundHalfEven(value.DecimalPlaces).PadFraction(value.DecimalPlaces).ToPlainString();
                }

                return NumberFormatter.Format(_locale, value.Function == "integer" ? value.Number.Truncate() : value.Number, value.MinInteger, value.MinFraction, value.MaxFraction, value.Percent, value.Grouping);
        }
    }

    private Value Resolve(Mf2Expression expression, string? external = null)
    {
        var fallbackText = expression.Operand is null
            ? "{:" + expression.Function!.Name + "}"
            : expression.Operand.Variable is { } variableName ? "{$" + variableName + "}" : "{|" + EscapeLiteral(expression.Operand.Literal!.Value) + "|}";

        Value? operand = null;
        if (expression.Operand is { } o)
        {
            if (o.Variable is { } name)
            {
                operand = Variable(name, fallbackText, external);
            }
            else
            {
                operand = new Value { Kind = Kind.String, Text = o.Literal!.Value, FallbackText = fallbackText };
            }
        }

        if (expression.Function is null)
        {
            return operand!.Kind == Kind.Fallback ? Fallback(fallbackText) : operand;
        }

        return Apply(expression.Function, operand, fallbackText);
    }

    /// <summary>The value of a variable: a declaration is resolved when it is first used (so errors come in the order the message uses its variables), otherwise it is an argument.</summary>
    private Value Variable(string name, string fallbackText, string? external)
    {
        if (name != external)
        {
            if (_vars.TryGetValue(name, out var done))
            {
                return done;
            }

            if (_declarations.TryGetValue(name, out var declaration))
            {
                return _vars[name] = Resolve(declaration.Expression, declaration.IsInput ? declaration.Name : null);
            }
        }

        return Lookup(name, fallbackText);
    }

    private Value Lookup(string name, string fallbackText)
    {
        if (!_args.TryGetValue(name, out var raw) || raw is null)
        {
            _errors.Add("unresolved-variable");
            return Fallback(fallbackText);
        }

        switch (raw)
        {
            case string s:
                return new Value { Kind = Kind.String, Text = s, FallbackText = fallbackText };
            case DecimalValue d:
                return NumberOf(d, fallbackText);
            case int or long or short or byte or sbyte or ushort or uint or ulong:
                return NumberOf(DecimalValue.FromInt64(Convert.ToInt64(raw, CultureInfo.InvariantCulture)), fallbackText);
            case double or float or decimal:
                return DecimalValue.TryFromDouble(Convert.ToDouble(raw, CultureInfo.InvariantCulture), out var parsed) ? NumberOf(parsed, fallbackText) : Fallback(fallbackText);
            default:
                return new Value { Kind = Kind.String, Text = Convert.ToString(raw, CultureInfo.InvariantCulture) ?? string.Empty, FallbackText = fallbackText };
        }
    }

    private static Value NumberOf(DecimalValue number, string fallbackText) => new() { Kind = Kind.Number, Number = number, FallbackText = fallbackText };

    private static Value Fallback(string text) => new() { Kind = Kind.Fallback, Text = text, FallbackText = text };

    private static string EscapeLiteral(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("|", "\\|", StringComparison.Ordinal);

    private Value Apply(Mf2Function function, Value? operand, string fallbackText)
    {
        switch (function.Name)
        {
            case "string":
                return ApplyString(function, operand, fallbackText);
            case "number":
            case "integer":
                return ApplyNumber(function, operand, fallbackText);
            case "test:select":
            case "test:format":
            case "test:function":
                return ApplyTest(function, operand, fallbackText);
            default:
                _errors.Add("unknown-function");
                return Fallback(fallbackText);
        }
    }

    private Value ApplyString(Mf2Function function, Value? operand, string fallbackText)
    {
        if (operand is null)
        {
            _errors.Add("bad-operand");
            return Fallback(fallbackText);
        }

        return new Value { Kind = Kind.String, Text = operand.Kind == Kind.Number ? operand.Number.ToPlainString() : operand.Text, Function = "string", FallbackText = fallbackText };
    }

    private Value ApplyNumber(Mf2Function function, Value? operand, string fallbackText)
    {
        var number = NumericOperand(operand, fallbackText, out var failed);
        if (failed)
        {
            return Fallback(fallbackText);
        }

        var integer = function.Name == "integer";
        if (integer)
        {
            number.MinFraction = 0;
            number.MaxFraction = 0;
        }

        number.Function = function.Name;
        var lockedBefore = number.SelectLocked;
        foreach (var option in function.Options)
        {
            var fromVariable = option.Value.Variable is not null;
            var text = OptionText(option.Value);
            if (text is null)
            {
                continue;
            }

            switch (option.Name)
            {
                case "select":
                    if (fromVariable || (text != "plural" && text != "ordinal" && text != "exact"))
                    {
                        _errors.Add("bad-option");
                        number.SelectorBroken = true;
                    }
                    else
                    {
                        number.Select = text == "exact" ? SelectMode.Exact : text == "ordinal" ? SelectMode.Ordinal : SelectMode.Plural;
                        number.SelectLocked = true;
                    }

                    break;
                case "minimumFractionDigits" when !integer:
                case "maximumFractionDigits" when !integer:
                case "minimumIntegerDigits":
                    if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var digits))
                    {
                        _errors.Add("bad-option");
                    }
                    else if (option.Name == "minimumFractionDigits")
                    {
                        number.MinFraction = digits;
                        number.MaxFraction = Math.Max(number.MaxFraction, digits);
                    }
                    else if (option.Name == "maximumFractionDigits")
                    {
                        number.MaxFraction = digits;
                        number.MinFraction = Math.Min(number.MinFraction, digits);
                    }
                    else
                    {
                        number.MinInteger = digits;
                    }

                    break;
                case "useGrouping":
                    number.Grouping = text != "never";
                    break;
                case "style":
                    number.Percent = text == "percent";
                    break;
            }
        }

        if (lockedBefore && function.Options.Find(o => o.Name == "select") is null)
        {
            // A selector's select option cannot be changed by annotating its result again: the re-annotation is reported and the value formats but no longer selects.
            _errors.Add("bad-option");
            number.SelectorBroken = true;
        }

        return number;
    }

    private Value ApplyTest(Mf2Function function, Value? operand, string fallbackText)
    {
        var number = NumericOperand(operand, fallbackText, out var failed);
        if (failed)
        {
            return Fallback(fallbackText);
        }

        number.Function = function.Name;
        foreach (var option in function.Options)
        {
            var text = OptionText(option.Value);
            if (text is null)
            {
                continue;
            }

            if (option.Name == "decimalPlaces" && function.Name != "test:format")
            {
                if (text is "0" or "1")
                {
                    number.DecimalPlaces = text == "1" ? 1 : 0;
                }
                else
                {
                    _errors.Add("bad-option");
                    return Fallback(fallbackText);
                }
            }
            else if (option.Name == "fails")
            {
                if (text is "never" or "select" or "format" or "always")
                {
                    number.Fails = text;
                }
                else
                {
                    _errors.Add("bad-option");
                    return Fallback(fallbackText);
                }
            }
        }

        return number;
    }

    private Value NumericOperand(Value? operand, string fallbackText, out bool failed)
    {
        failed = false;
        if (operand is null || operand.Kind == Kind.Fallback)
        {
            _errors.Add("bad-operand");
            failed = true;
            return Fallback(fallbackText);
        }

        if (operand.Kind == Kind.Number)
        {
            var copy = operand.Copy();
            copy.FallbackText = fallbackText;
            return copy;
        }

        if (DecimalValue.TryParseLiteral(operand.Text, out var parsed))
        {
            return NumberOf(parsed, fallbackText);
        }

        _errors.Add("bad-operand");
        failed = true;
        return Fallback(fallbackText);
    }

    /// <summary>The text of an option value, or null when it is a variable that cannot be resolved (reported as unresolved-variable).</summary>
    private string? OptionText(Mf2Operand operand)
    {
        if (operand.Literal is { } literal)
        {
            return literal.Value;
        }

        var name = operand.Variable!;
        var value = Variable(name, "{$" + name + "}", null);
        return value.Kind switch
        {
            Kind.String => value.Text,
            Kind.Number => value.Number.ToPlainString(),
            _ => null,
        };
    }
}

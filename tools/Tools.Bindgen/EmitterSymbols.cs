using System;
using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Tools.Bindgen;

internal sealed partial class Emitter
{
    private readonly Dictionary<string, CValue> _values = new(StringComparer.Ordinal);
    private readonly HashSet<string> _evaluating = new(StringComparer.Ordinal);
    private Dictionary<string, CEnum>? _memberOwner;

    internal BindgenConfig Config => _config;

    /// <summary>The value of a named constant: an enum member or an object-like <c>#define</c>.</summary>
    internal CValue Lookup(string name)
    {
        if (_values.TryGetValue(name, out var known))
        {
            return known;
        }

        _memberOwner ??= _model.Enums.Values.SelectMany(e => e.Members.Select(m => (m.Name, Enum: e))).GroupBy(p => p.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Enum, StringComparer.Ordinal);
        if (_memberOwner.TryGetValue(name, out var owner))
        {
            EnumValues(owner);
            return _values[name];
        }

        if (_model.Defines.TryGetValue(name, out var define))
        {
            if (!_evaluating.Add(name))
            {
                throw new BindgenException($"The constant '{name}' is defined in terms of itself.");
            }

            try
            {
                var value = Evaluate(CLexer.Lex(define.Value));
                _values[name] = value;
                return value;
            }
            finally
            {
                _evaluating.Remove(name);
            }
        }

        throw new BindgenException($"A constant expression uses '{name}', which no header read defines.");
    }

    internal CValue Evaluate(IReadOnlyList<Token> tokens) => new ConstEvaluator(Lookup).Evaluate(tokens);

    /// <summary>The members of an enum with their values: an explicit value, or the one after the member before.</summary>
    internal IReadOnlyList<(string Name, long Value)> EnumValues(CEnum e)
    {
        var key = "enum " + e.Name;
        if (!_evaluating.Add(key))
        {
            throw new BindgenException($"The enum '{e.Name}' is defined in terms of itself.");
        }

        try
        {
            var result = new List<(string, long)>();
            long next = 0;
            foreach (var member in e.Members)
            {
                var value = member.Value is null ? next : (long)Evaluate(member.Value).Value;
                _values[member.Name] = new CValue(value, IntKind.Int);
                result.Add((member.Name, value));
                next = value + 1;
            }

            return result;
        }
        finally
        {
            _evaluating.Remove(key);
        }
    }
}

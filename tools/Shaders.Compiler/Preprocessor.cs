using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace DotNetGE.Shaders.Compiler;

/// <summary>
/// The Features a Shader can declare with <c>#require</c> and <c>#optional</c> (ADR 0022), by the kebab-case names of the RHI's <c>Feature</c> enum, and
/// the WGSL extension a Feature turns on. The compiler cannot reference the RHI, so a Case keeps this list equal to <c>FeatureNames.All</c>.
/// </summary>
public static class ShaderFeatures
{
    /// <summary>Every Feature name, in the order of the RHI's <c>Feature</c> enum.</summary>
    public static IReadOnlyList<string> Names { get; } =
    [
        "depth-clip-control", "depth32float-stencil8", "texture-compression-bc", "timestamp-query", "indirect-first-instance", "float32-filterable",
        "float32-blendable", "rg11b10ufloat-renderable", "clip-distances", "dual-source-blending", "persistent-mapped-staging", "texture-compression-astc",
        "texture-compression-etc2",
    ];

    /// <summary>The WGSL extension that using <paramref name="feature"/> in a Shader needs, or <c>null</c> when the Feature changes no WGSL.</summary>
    public static string? ExtensionOf(string feature) => feature switch
    {
        "clip-distances" => "clip_distances",
        "dual-source-blending" => "dual_source_blending",
        _ => null,
    };

    /// <summary>The Feature a WGSL extension needs, or <c>null</c> for an extension that is no Feature.</summary>
    public static string? FeatureOf(string extension) => extension switch
    {
        "clip_distances" => "clip-distances",
        "dual_source_blending" => "dual-source-blending",
        _ => null,
    };
}

/// <summary>A Feature a Shader may use, declared with <c>#optional &lt;feature&gt; as &lt;TOGGLE&gt;</c>.</summary>
/// <param name="Feature">The kebab-case Feature name.</param>
/// <param name="Toggle">The name <c>#if</c> tests.</param>
public sealed record OptionalFeature(string Feature, string Toggle);

internal sealed record SourceLine(string File, int FileLine, string Text);

internal sealed record VariantDeclaration(string Name, IReadOnlyList<string> Toggles, SourceSpan Span);

internal abstract class ToggleExpression
{
    public abstract bool Evaluate(HashSet<string> on);

    public abstract void Collect(List<string> names);
}

internal sealed class ToggleName(string name) : ToggleExpression
{
    public string Name { get; } = name;

    public override bool Evaluate(HashSet<string> on) => on.Contains(Name);

    public override void Collect(List<string> names) => names.Add(Name);
}

internal sealed class ToggleNot(ToggleExpression operand) : ToggleExpression
{
    public override bool Evaluate(HashSet<string> on) => !operand.Evaluate(on);

    public override void Collect(List<string> names) => operand.Collect(names);
}

internal sealed class ToggleBinary(bool and, ToggleExpression left, ToggleExpression right) : ToggleExpression
{
    public override bool Evaluate(HashSet<string> on) => and ? left.Evaluate(on) && right.Evaluate(on) : left.Evaluate(on) || right.Evaluate(on);

    public override void Collect(List<string> names)
    {
        left.Collect(names);
        right.Collect(names);
    }
}

/// <summary>The result of reading a Shader's directives: the expanded lines, what the Shader declares and the parsed conditions.</summary>
internal sealed class PreprocessedShader
{
    public List<SourceLine> Lines { get; } = [];

    public List<int> LineOffsets { get; } = [];

    public List<string> Required { get; } = [];

    public List<OptionalFeature> Optional { get; } = [];

    public List<VariantDeclaration> Variants { get; } = [];

    public Dictionary<string, SourceSpan> FeatureSpans { get; } = new(StringComparer.Ordinal);

    public Dictionary<int, ToggleExpression> Conditions { get; } = [];

    public HashSet<int> DirectiveLines { get; } = [];
}

/// <summary>
/// The preprocessing layer of ADR 0009: line-based directives, so the WGSL that remains is standard WGSL. <c>#import</c> splices a named source in
/// once; <c>#require</c>, <c>#optional</c> and <c>#variant</c> declare Features and Variants; <c>#if</c> with <c>#else</c> and <c>#endif</c> tests the
/// toggles of the Variant being built. Directive lines and inactive lines become empty lines, so a line number in a diagnostic is the author's.
/// </summary>
internal static class Preprocessor
{
    public static PreprocessedShader Read(string source, Func<string, string?>? imports, DiagnosticBag bag)
    {
        var shader = new PreprocessedShader();
        var offset = 0;
        var done = new HashSet<string>(StringComparer.Ordinal);
        var stack = new List<string>();

        void Add(string file, int fileLine, string text)
        {
            shader.Lines.Add(new SourceLine(file, fileLine, text));
            shader.LineOffsets.Add(offset);
            offset += text.Length + 1;
        }

        SourceSpan Here(int length = 0) => new(offset, length, shader.Lines.Count + 1, 1);

        void Expand(string file, string text)
        {
            var lines = SplitLines(text);
            for (var i = 0; i < lines.Length; i++)
            {
                var trimmed = lines[i].TrimStart();
                if (!trimmed.StartsWith("#import", StringComparison.Ordinal) || (trimmed.Length > 7 && !char.IsWhiteSpace(trimmed[7])))
                {
                    Add(file, i + 1, lines[i]);
                    continue;
                }

                var argument = StripComment(trimmed[7..]).Trim();
                if (argument.Length >= 2 && argument[0] == '"' && argument[^1] == '"')
                {
                    argument = argument[1..^1];
                }

                if (argument.Length == 0 || argument.Any(char.IsWhiteSpace))
                {
                    bag.Report(Diagnostics.MalformedDirective, Here(), "'#import' needs one source name: #import \"name\".");
                    Add(file, i + 1, string.Empty);
                    continue;
                }

                if (stack.Contains(argument, StringComparer.Ordinal))
                {
                    bag.Report(Diagnostics.ImportCycle, Here(), "The import '" + argument + "' imports itself through " + string.Join(" -> ", stack.Append(argument)) + ".");
                    Add(file, i + 1, string.Empty);
                    continue;
                }

                if (!done.Add(argument))
                {
                    Add(file, i + 1, string.Empty);
                    continue;
                }

                var imported = imports?.Invoke(argument);
                if (imported is null)
                {
                    bag.Report(Diagnostics.ImportNotFound, Here(), "The import '" + argument + "' is not found.");
                    Add(file, i + 1, string.Empty);
                    continue;
                }

                stack.Add(argument);
                Expand(argument, imported);
                stack.RemoveAt(stack.Count - 1);
            }
        }

        Expand("<shader>", source);
        ReadDeclarations(shader, bag);
        return shader;
    }

    /// <summary>The toggles on and the Features of one Variant become the WGSL that the checker reads.</summary>
    public static string Render(PreprocessedShader shader, HashSet<string> on, IReadOnlyList<string> extensions)
    {
        var builder = new StringBuilder();
        var states = new List<(bool Parent, bool Taken, bool Active)>();
        var active = true;
        for (var i = 0; i < shader.Lines.Count; i++)
        {
            var text = shader.Lines[i].Text;
            var trimmed = text.TrimStart();
            if (trimmed.StartsWith('#'))
            {
                var word = DirectiveWord(trimmed);
                switch (word)
                {
                    case "if":
                        {
                            var value = active && shader.Conditions.TryGetValue(i, out var condition) && condition.Evaluate(on);
                            states.Add((active, value, value));
                            active = value;
                            break;
                        }

                    case "else" when states.Count > 0:
                        {
                            var (parent, taken, _) = states[^1];
                            var value = parent && !taken;
                            states[^1] = (parent, taken || value, value);
                            active = value;
                            break;
                        }

                    case "endif" when states.Count > 0:
                        active = states[^1].Parent;
                        states.RemoveAt(states.Count - 1);
                        break;
                }

                text = string.Empty;
            }
            else if (!active)
            {
                text = string.Empty;
            }

            if (i == 0 && extensions.Count > 0)
            {
                text = string.Concat(extensions.Select(e => "enable " + e + "; ")) + text;
            }

            builder.Append(text).Append('\n');
        }

        if (shader.Lines.Count == 0 && extensions.Count > 0)
        {
            builder.Append(string.Concat(extensions.Select(e => "enable " + e + "; "))).Append('\n');
        }

        return builder.ToString();
    }

    private static void ReadDeclarations(PreprocessedShader shader, DiagnosticBag bag)
    {
        var depth = 0;
        var elseSeen = new List<bool>();
        var used = new List<(string Name, SourceSpan Span)>();
        var toggles = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < shader.Lines.Count; i++)
        {
            var trimmed = shader.Lines[i].Text.TrimStart();
            if (!trimmed.StartsWith('#'))
            {
                continue;
            }

            var span = new SourceSpan(shader.LineOffsets[i], shader.Lines[i].Text.Length, i + 1, 1);
            var word = DirectiveWord(trimmed);
            var arguments = StripComment(trimmed[(1 + word.Length)..]).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            shader.DirectiveLines.Add(i);
            switch (word)
            {
                case "import":
                    // Consumed by the expansion; one that is left is a failed import, which was reported.
                    break;
                case "if":
                    depth++;
                    elseSeen.Add(false);
                    if (ParseCondition(string.Join(' ', arguments), span, bag) is { } condition)
                    {
                        shader.Conditions[i] = condition;
                        var names = new List<string>();
                        condition.Collect(names);
                        used.AddRange(names.Select(n => (n, span)));
                    }

                    break;
                case "else":
                    if (depth == 0 || elseSeen[^1])
                    {
                        bag.Report(Diagnostics.UnbalancedConditional, span, "'#else' has no open '#if' to continue.");
                    }
                    else
                    {
                        elseSeen[^1] = true;
                    }

                    break;
                case "endif":
                    if (depth == 0)
                    {
                        bag.Report(Diagnostics.UnbalancedConditional, span, "'#endif' has no open '#if' to close.");
                    }
                    else
                    {
                        depth--;
                        elseSeen.RemoveAt(elseSeen.Count - 1);
                    }

                    break;
                case "require":
                case "optional":
                case "variant":
                    if (depth > 0)
                    {
                        bag.Report(Diagnostics.MalformedDirective, span, "'#" + word + "' declares for the whole Shader and cannot sit inside '#if'.");
                        break;
                    }

                    ReadHeader(shader, word, arguments, span, bag, toggles);
                    break;
                default:
                    bag.Report(Diagnostics.UnknownDirective, span, "'#" + word + "' is not a directive; the directives are import, require, optional, variant, if, else and endif.");
                    break;
            }
        }

        if (depth > 0)
        {
            bag.Report(Diagnostics.UnbalancedConditional, new SourceSpan(0, 0, shader.Lines.Count, 1), $"{depth} '#if' directive(s) are never closed with '#endif'.");
        }

        foreach (var (name, span) in used)
        {
            if (!toggles.ContainsKey(name))
            {
                bag.Report(Diagnostics.UnknownToggle, span, "'" + name + "' is not a toggle; declare it with '#optional <feature> as " + name + "'.");
            }
        }

        foreach (var variant in shader.Variants)
        {
            foreach (var toggle in variant.Toggles.Where(t => !toggles.ContainsKey(t)))
            {
                bag.Report(Diagnostics.UnknownToggle, variant.Span, "The variant '" + variant.Name + "' names the toggle '" + toggle + "', which no '#optional' declares.");
            }
        }
    }

    private static void ReadHeader(PreprocessedShader shader, string word, string[] arguments, SourceSpan span, DiagnosticBag bag, Dictionary<string, string> toggles)
    {
        switch (word)
        {
            case "require":
                if (arguments.Length != 1)
                {
                    bag.Report(Diagnostics.MalformedDirective, span, "'#require' needs one Feature: #require <feature>.");
                    return;
                }

                if (!ShaderFeatures.Names.Contains(arguments[0], StringComparer.Ordinal))
                {
                    bag.Report(Diagnostics.UnknownFeature, span, "'" + arguments[0] + "' is not a Feature; the Features are " + string.Join(", ", ShaderFeatures.Names) + ".");
                    return;
                }

                if (shader.Required.Contains(arguments[0], StringComparer.Ordinal) || shader.Optional.Any(o => o.Feature == arguments[0]))
                {
                    bag.Report(Diagnostics.DuplicateToggle, span, "The Feature '" + arguments[0] + "' is already declared.");
                    return;
                }

                shader.Required.Add(arguments[0]);
                shader.FeatureSpans[arguments[0]] = span;
                break;
            case "optional":
                if (arguments.Length != 3 || arguments[1] != "as" || !IsIdentifier(arguments[2]))
                {
                    bag.Report(Diagnostics.MalformedDirective, span, "'#optional' needs a Feature and a toggle: #optional <feature> as <TOGGLE>.");
                    return;
                }

                if (!ShaderFeatures.Names.Contains(arguments[0], StringComparer.Ordinal))
                {
                    bag.Report(Diagnostics.UnknownFeature, span, "'" + arguments[0] + "' is not a Feature; the Features are " + string.Join(", ", ShaderFeatures.Names) + ".");
                    return;
                }

                if (toggles.ContainsKey(arguments[2]) || shader.Required.Contains(arguments[0], StringComparer.Ordinal) || shader.Optional.Any(o => o.Feature == arguments[0]))
                {
                    bag.Report(Diagnostics.DuplicateToggle, span, "The toggle '" + arguments[2] + "' or the Feature '" + arguments[0] + "' is already declared.");
                    return;
                }

                toggles[arguments[2]] = arguments[0];
                shader.Optional.Add(new OptionalFeature(arguments[0], arguments[2]));
                shader.FeatureSpans[arguments[0]] = span;
                break;
            default:
                if (arguments.Length == 0 || !IsIdentifier(arguments[0]))
                {
                    bag.Report(Diagnostics.MalformedDirective, span, "'#variant' needs a name and the toggles it turns on: #variant <Name> [<TOGGLE> ...].");
                    return;
                }

                if (shader.Variants.Any(v => v.Name == arguments[0]))
                {
                    bag.Report(Diagnostics.DuplicateVariant, span, "The variant '" + arguments[0] + "' is declared twice.");
                    return;
                }

                shader.Variants.Add(new VariantDeclaration(arguments[0], arguments.Skip(1).Distinct(StringComparer.Ordinal).ToArray(), span));
                break;
        }
    }

    private static string DirectiveWord(string trimmed)
    {
        var end = 1;
        while (end < trimmed.Length && (char.IsAsciiLetterOrDigit(trimmed[end]) || trimmed[end] == '_'))
        {
            end++;
        }

        return trimmed[1..end];
    }

    private static string StripComment(string text)
    {
        var comment = text.IndexOf("//", StringComparison.Ordinal);
        return comment < 0 ? text : text[..comment];
    }

    private static bool IsIdentifier(string text) =>
        text.Length > 0 && (char.IsAsciiLetter(text[0]) || text[0] == '_') && text.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    internal static string[] SplitLines(string text)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        return lines.Length > 0 && lines[^1].Length == 0 ? lines[..^1] : lines;
    }

    // ---- #if conditions: names, !, &&, || and parentheses -----------------------------------------------------------------

    private static ToggleExpression? ParseCondition(string text, SourceSpan span, DiagnosticBag bag)
    {
        var tokens = new List<string>();
        for (var i = 0; i < text.Length;)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (c is '!' or '(' or ')')
            {
                tokens.Add(c.ToString());
                i++;
            }
            else if (c is '&' or '|' && i + 1 < text.Length && text[i + 1] == c)
            {
                tokens.Add(new string(c, 2));
                i += 2;
            }
            else if (char.IsAsciiLetter(c) || c == '_')
            {
                var start = i;
                while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] == '_'))
                {
                    i++;
                }

                tokens.Add(text[start..i]);
            }
            else
            {
                bag.Report(Diagnostics.MalformedDirective, span, "'#if' takes toggle names with !, && and || and parentheses; '" + c + "' is not allowed.");
                return null;
            }
        }

        var position = 0;
        ToggleExpression? Or()
        {
            var left = And();
            while (left is not null && position < tokens.Count && tokens[position] == "||")
            {
                position++;
                var right = And();
                left = right is null ? null : new ToggleBinary(false, left, right);
            }

            return left;
        }

        ToggleExpression? And()
        {
            var left = Unary();
            while (left is not null && position < tokens.Count && tokens[position] == "&&")
            {
                position++;
                var right = Unary();
                left = right is null ? null : new ToggleBinary(true, left, right);
            }

            return left;
        }

        ToggleExpression? Unary()
        {
            if (position >= tokens.Count)
            {
                return null;
            }

            var token = tokens[position++];
            switch (token)
            {
                case "!":
                    return Unary() is { } operand ? new ToggleNot(operand) : null;
                case "(":
                    {
                        var inner = Or();
                        if (inner is null || position >= tokens.Count || tokens[position] != ")")
                        {
                            return null;
                        }

                        position++;
                        return inner;
                    }

                default:
                    return token is ")" or "&&" or "||" ? null : new ToggleName(token);
            }
        }

        var result = Or();
        if (result is null || position != tokens.Count)
        {
            bag.Report(Diagnostics.MalformedDirective, span, "'#if' needs a condition of toggle names, such as '#if DUAL_SOURCE && !CLIP'.");
            return null;
        }

        return result;
    }
}

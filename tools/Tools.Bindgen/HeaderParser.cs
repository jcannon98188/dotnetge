using System;
using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Tools.Bindgen;

/// <summary>A C type as the generator needs it: a normalised base name (<c>unsigned int</c>, <c>SDL_Window</c>) and how many pointers deep.</summary>
internal sealed record CType(string Name, int Pointers)
{
    public CType Pointer(int more) => new(Name, Pointers + more);
}

internal sealed record CParam(string Name, CType Type);

/// <summary>A function declaration. <see cref="Problem"/> says why it could not be read; it is only raised when the function is bound.</summary>
internal sealed record CFunction(string Name, CType Returns, IReadOnlyList<CParam> Params, string? Problem);

/// <summary>A field of a struct or union. <see cref="ArrayLength"/> holds the tokens of the length expression of an array field.</summary>
internal sealed record CField(string Name, CType Type, IReadOnlyList<Token>? ArrayLength);

/// <summary>A struct or union; a struct without <see cref="Fields"/> and without <see cref="Defined"/> is opaque (only ever used through pointers).</summary>
internal sealed record CRecord(string Name, bool IsUnion, bool Defined, IReadOnlyList<CField> Fields, string? Problem);

/// <summary>An enum member: its name and the tokens of its value, or null to continue from the member before.</summary>
internal sealed record CEnumMember(string Name, IReadOnlyList<Token>? Value);

internal sealed record CEnum(string Name, IReadOnlyList<CEnumMember> Members);

/// <summary>A typedef: an alias of another type, or a function pointer (carried as a plain native integer).</summary>
internal sealed record CTypedef(string Name, CType? Target, bool IsFunctionPointer);

/// <summary>Everything the generator found in the headers it was given.</summary>
internal sealed class HeaderModel
{
    public Dictionary<string, CFunction> Functions { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, CTypedef> Typedefs { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, CRecord> Records { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, CEnum> Enums { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, CDefine> Defines { get; } = new(StringComparer.Ordinal);
}

/// <summary>Reads declarations from C headers: the subset of C that the SDL3 headers use for their public API.</summary>
internal static class HeaderParser
{
    private static readonly HashSet<string> Dropped = new(StringComparer.Ordinal)
    {
        "extern", "SDL_DECLSPEC", "const", "volatile", "SDL_MALLOC", "SDL_NORETURN", "SDL_DEPRECATED", "register", "restrict", "SDLCALL",
    };

    public static void Parse(string header, string fileName, HeaderModel model)
    {
        var (code, defines) = CPreprocessor.Process(header, fileName);
        foreach (var define in defines)
        {
            model.Defines[define.Name] = define;
        }

        foreach (var statement in Statements(CLexer.Lex(code)))
        {
            if (statement.Count == 0)
            {
                continue;
            }

            if (statement[0].Is("typedef"))
            {
                ParseTypedef(statement, model);
            }
            else if (statement[0].Is("extern") && statement.Any(t => t.Is("SDLCALL")))
            {
                var function = ParseFunction(statement);
                model.Functions[function.Name] = function;
            }
        }
    }

    /// <summary>Reads one declaration written the way a header would write it, such as the extra declarations of the config.</summary>
    public static void ParseDeclaration(string declaration, string origin, HeaderModel model)
    {
        var (code, _) = CPreprocessor.Process(declaration, origin);
        foreach (var statement in Statements(CLexer.Lex(code)))
        {
            if (statement.Count > 0 && statement.Any(t => t.Is("SDLCALL")))
            {
                var function = ParseFunction(statement);
                model.Functions[function.Name] = function;
            }
        }
    }

    /// <summary>Splits the token stream into top-level statements: up to a <c>;</c> at brace depth zero, or to the closing brace of a function body.</summary>
    private static IEnumerable<List<Token>> Statements(List<Token> tokens)
    {
        var current = new List<Token>();
        var depth = 0;
        foreach (var token in tokens)
        {
            if (token.Is("{"))
            {
                depth++;
            }
            else if (token.Is("}"))
            {
                depth--;
                if (depth == 0 && current.Count > 0 && !current[0].Is("typedef") && !current[0].Is("struct") && !current[0].Is("union") && !current[0].Is("enum"))
                {
                    current.Add(token);
                    yield return current;
                    current = [];
                    continue;
                }
            }

            if (depth == 0 && token.Is(";"))
            {
                yield return current;
                current = [];
                continue;
            }

            current.Add(token);
        }

        if (current.Count > 0)
        {
            yield return current;
        }
    }

    private static void ParseTypedef(List<Token> statement, HeaderModel model)
    {
        // typedef struct|union|enum [Tag] { ... } Name;
        var body = statement.FindIndex(t => t.Is("{"));
        if (body > 0 && statement[1].Is("enum"))
        {
            var close = statement.FindLastIndex(t => t.Is("}"));
            var name = statement[close + 1].Text;
            model.Enums[name] = new CEnum(name, ParseEnumMembers(statement.GetRange(body + 1, close - body - 1)));
            return;
        }

        if (body > 0 && (statement[1].Is("struct") || statement[1].Is("union")))
        {
            var close = statement.FindLastIndex(t => t.Is("}"));
            var name = statement[close + 1].Text;
            model.Records[name] = ParseRecord(name, statement[1].Is("union"), statement.GetRange(body + 1, close - body - 1));
            return;
        }

        // typedef struct Tag Name;  (an opaque handle, unless the type is defined elsewhere)
        if (statement.Count == 4 && (statement[1].Is("struct") || statement[1].Is("union")) && statement[3].Kind == TokenKind.Identifier)
        {
            var name = statement[3].Text;
            if (!model.Records.TryGetValue(name, out var existing) || !existing.Defined)
            {
                model.Records[name] = new CRecord(name, statement[1].Is("union"), false, [], null);
            }

            return;
        }

        // typedef <ret> (SDLCALL *Name)(...);
        var paren = statement.FindIndex(t => t.Is("("));
        if (paren > 0)
        {
            var star = statement.FindIndex(paren, t => t.Is("*"));
            if (star > 0 && star + 1 < statement.Count && statement[star + 1].Kind == TokenKind.Identifier)
            {
                var name = statement[star + 1].Text;
                model.Typedefs[name] = new CTypedef(name, null, true);
            }

            return;
        }

        // typedef <type> Name;
        if (statement.Count >= 3 && statement[^1].Kind == TokenKind.Identifier)
        {
            var name = statement[^1].Text;
            model.Typedefs[name] = new CTypedef(name, ParseType(statement.GetRange(1, statement.Count - 2)), false);
        }
    }

    private static List<CEnumMember> ParseEnumMembers(List<Token> body)
    {
        var members = new List<CEnumMember>();
        foreach (var part in SplitTopLevel(body, ","))
        {
            if (part.Count == 0)
            {
                continue;
            }

            members.Add(part.Count > 2 && part[1].Is("=") ? new CEnumMember(part[0].Text, part.GetRange(2, part.Count - 2)) : new CEnumMember(part[0].Text, null));
        }

        return members;
    }

    private static CRecord ParseRecord(string name, bool isUnion, List<Token> body)
    {
        var fields = new List<CField>();
        foreach (var declaration in SplitTopLevel(body, ";"))
        {
            if (declaration.Count == 0)
            {
                continue;
            }

            if (declaration.Any(t => t.Is("{") || t.Is(":") || t.Is("(")))
            {
                return new CRecord(name, isUnion, true, [], $"{name} has a field this generator cannot read (a nested type, bit-field or function pointer): {string.Join(' ', declaration)}");
            }

            // The first declarator carries the type words and its own stars; later ones (after a comma) carry only stars and a name.
            CType? baseType = null;
            foreach (var part in SplitTopLevel(declaration, ","))
            {
                var tokens = part.Where(t => !Dropped.Contains(t.Text)).ToList();
                IReadOnlyList<Token>? length = null;
                var bracket = tokens.FindIndex(t => t.Is("["));
                if (bracket >= 0)
                {
                    var close = tokens.FindLastIndex(t => t.Is("]"));
                    length = tokens.GetRange(bracket + 1, close - bracket - 1);
                    tokens = tokens.GetRange(0, bracket);
                }

                var nameToken = tokens[^1];
                tokens.RemoveAt(tokens.Count - 1);
                baseType ??= ParseType(tokens.Where(t => !t.Is("*")).ToList());
                fields.Add(new CField(nameToken.Text, baseType.Pointer(tokens.Count(t => t.Is("*"))), length));
            }
        }
        return new CRecord(name, isUnion, true, fields, null);
    }

    private static CFunction ParseFunction(List<Token> statement)
    {
        var call = statement.FindIndex(t => t.Is("SDLCALL"));
        var open = statement.FindIndex(call, t => t.Is("("));
        var name = statement[open - 1].Text;
        var returnTokens = statement.GetRange(0, call).Where(t => !Dropped.Contains(t.Text)).ToList();
        var returns = ParseType(returnTokens);

        // The parameter list runs to the parenthesis that closes the one at 'open'.
        var depth = 0;
        var close = open;
        for (var i = open; i < statement.Count; i++)
        {
            if (statement[i].Is("("))
            {
                depth++;
            }
            else if (statement[i].Is(")") && --depth == 0)
            {
                close = i;
                break;
            }
        }

        var parameters = new List<CParam>();
        string? problem = null;
        var list = statement.GetRange(open + 1, close - open - 1);
        var index = 0;
        foreach (var part in SplitTopLevel(list, ","))
        {
            var tokens = part.Where(t => !Dropped.Contains(t.Text)).ToList();
            if (tokens.Count == 1 && tokens[0].Is("void") && parameters.Count == 0)
            {
                continue;
            }

            if (tokens.Any(t => t.Is("(") || t.Is("...")))
            {
                problem = $"{name} has a parameter this generator cannot read (a function pointer or varargs): {string.Join(' ', part)}";
                break;
            }

            var named = tokens.Count >= 2 && tokens[^1].Kind == TokenKind.Identifier && !IsTypeWord(tokens[^1].Text) && !(tokens.Count == 2 && tokens[0].Is("unsigned"));
            var paramName = named ? tokens[^1].Text : "arg" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var typeTokens = named ? tokens.GetRange(0, tokens.Count - 1) : tokens;
            var pointers = typeTokens.Count(t => t.Is("*"));
            parameters.Add(new CParam(paramName, ParseType(typeTokens.Where(t => !t.Is("*")).ToList()).Pointer(pointers)));
            index++;
        }

        return new CFunction(name, returns, parameters, problem);
    }

    private static bool IsTypeWord(string text) => text is "int" or "char" or "short" or "long" or "float" or "double" or "void" or "bool";

    /// <summary>Turns type tokens (no declarator name) into a normalised type: qualifiers and the struct/enum/union keywords removed, <c>*</c> counted.</summary>
    private static CType ParseType(List<Token> tokens)
    {
        var pointers = tokens.Count(t => t.Is("*"));
        var words = tokens.Where(t => t.Kind == TokenKind.Identifier && !Dropped.Contains(t.Text) && t.Text is not ("struct" or "enum" or "union")).Select(t => t.Text).ToList();
        return new CType(string.Join(' ', words), pointers);
    }

    /// <summary>Splits at a separator that is not inside parentheses, brackets or braces.</summary>
    private static List<List<Token>> SplitTopLevel(List<Token> tokens, string separator)
    {
        var parts = new List<List<Token>> { new() };
        var depth = 0;
        foreach (var token in tokens)
        {
            if (token.Is("(") || token.Is("[") || token.Is("{"))
            {
                depth++;
            }
            else if (token.Is(")") || token.Is("]") || token.Is("}"))
            {
                depth--;
            }

            if (depth == 0 && token.Is(separator))
            {
                parts.Add([]);
            }
            else
            {
                parts[^1].Add(token);
            }
        }

        return parts;
    }
}

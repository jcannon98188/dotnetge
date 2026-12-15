using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

namespace DotNetGE.Shaders.Compiler;

/// <summary>Recursive descent parser for the WGSL grammar. Stops at the first syntax error (one stable, named diagnostic).</summary>
internal sealed class Parser
{
    private const int MaxNesting = 128;

    private static readonly HashSet<string> s_keywords =
    [
        "alias", "break", "case", "const", "const_assert", "continue", "continuing", "default", "diagnostic", "discard", "else", "enable",
        "false", "fn", "for", "if", "let", "loop", "override", "requires", "return", "struct", "switch", "true", "var", "while",
    ];

    private static readonly HashSet<string> s_reserved = new(StringComparer.Ordinal)
    {
        "NULL", "Self", "abstract", "active", "alignas", "alignof", "as", "asm", "asm_fragment", "async", "attribute", "auto", "await", "become",
        "binding_array", "cast", "catch", "class", "co_await", "co_return", "co_yield", "coherent", "column_major", "common", "compile",
        "compile_fragment", "concept", "const_cast", "consteval", "constexpr", "constinit", "crate", "debugger", "decltype", "delete", "demote",
        "demote_to_helper", "do", "dynamic_cast", "enum", "explicit", "export", "extends", "extern", "external", "fallthrough", "filter", "final",
        "finally", "friend", "from", "fxgroup", "get", "goto", "groupshared", "highp", "impl", "implements", "import", "inline", "instanceof",
        "interface", "layout", "lowp", "macro", "macro_rules", "match", "mediump", "meta", "mod", "module", "move", "mut", "mutable", "namespace",
        "new", "nil", "noexcept", "noinline", "nointerpolation", "noperspective", "null", "nullptr", "of", "operator", "package", "packoffset",
        "partition", "pass", "patch", "pixelfragment", "precise", "precision", "premerge", "priv", "protected", "pub", "public", "readonly", "ref",
        "regardless", "register", "reinterpret_cast", "require", "resource", "restrict", "self", "set", "shared", "sizeof", "smooth", "snorm",
        "static", "static_assert", "static_cast", "std", "subroutine", "super", "target", "template", "this", "thread_local", "throw", "trait",
        "try", "type", "typedef", "typeid", "typename", "typeof", "union", "unless", "unorm", "unsafe", "unsized", "use", "using", "varying",
        "virtual", "volatile", "wgsl", "where", "with", "writeonly", "yield",
    };

    private static readonly HashSet<string> s_attributes =
    [
        "align", "binding", "blend_src", "builtin", "compute", "const", "diagnostic", "fragment", "group", "id", "interpolate", "invariant",
        "location", "must_use", "size", "vertex", "workgroup_size",
    ];

    private sealed class ParseAbort : Exception
    {
    }

    private readonly SourceText _source;
    private readonly List<Token> _tokens;
    private readonly DiagnosticBag _diagnostics;
    private int _pos;
    private int _depth;
    private int _prevEnd;

    private Parser(SourceText source, List<Token> tokens, DiagnosticBag diagnostics)
    {
        _source = source;
        _tokens = tokens;
        _diagnostics = diagnostics;
    }

    public static bool IsKeyword(string word) => s_keywords.Contains(word);

    public static bool IsReserved(string word) => s_reserved.Contains(word);

    /// <summary>Parses the module, or returns <c>null</c> after reporting the first syntax error.</summary>
    public static ModuleNode? Parse(SourceText source, List<Token> tokens, DiagnosticBag diagnostics)
    {
        var parser = new Parser(source, tokens, diagnostics);
        try
        {
            return parser.ParseModule();
        }
        catch (ParseAbort)
        {
            return null;
        }
    }

    // ---- token plumbing ----------------------------------------------------------------------------------------------------

    private Token Cur => _tokens[_pos];

    private Token PeekAt(int n) => _tokens[Math.Min(_pos + n, _tokens.Count - 1)];

    private bool At(TokenKind kind) => Cur.Kind == kind;

    private bool AtWord(string word) => Cur.Kind == TokenKind.Ident && Cur.Text == word;

    private Token Next()
    {
        var token = _tokens[_pos];
        if (token.Kind != TokenKind.EndOfFile)
        {
            _pos++;
        }

        _prevEnd = token.End;
        return token;
    }

    private SourceSpan SpanOf(Token token) => _source.Span(token.Start, token.Length);

    private SourceSpan SpanFrom(Token start) => _source.Span(start.Start, Math.Max(0, _prevEnd - start.Start));

    private static string Describe(Token token) => token.Kind == TokenKind.EndOfFile ? "the end of the file" : "'" + token.Text + "'";

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private void Fail(DiagnosticDescriptor descriptor, Token at, string message)
    {
        _diagnostics.Report(descriptor, SpanOf(at), message);
        throw new ParseAbort();
    }

    private Token Expect(TokenKind kind, string display)
    {
        if (Cur.Kind != kind)
        {
            Fail(Diagnostics.ExpectedToken, Cur, $"Expected '{display}' but found {Describe(Cur)}.");
        }

        return Next();
    }

    private void ExpectWord(string word)
    {
        if (!AtWord(word))
        {
            Fail(Diagnostics.ExpectedToken, Cur, $"Expected '{word}' but found {Describe(Cur)}.");
        }

        Next();
    }

    private void Enter()
    {
        if (++_depth > MaxNesting)
        {
            Fail(Diagnostics.NestingTooDeep, Cur, $"The nesting is deeper than {MaxNesting} levels.");
        }
    }

    private void Leave() => _depth--;

    /// <summary>Reads the name of a declaration: an identifier that is neither a keyword nor a reserved word.</summary>
    private (string Name, SourceSpan Span) ExpectDeclName()
    {
        if (At(TokenKind.Underscore))
        {
            Fail(Diagnostics.InvalidIdentifier, Cur, "A lone underscore cannot be used as a name.");
        }

        if (!At(TokenKind.Ident))
        {
            Fail(Diagnostics.ExpectedIdentifier, Cur, $"Expected a name but found {Describe(Cur)}.");
        }

        var token = Next();
        if (s_keywords.Contains(token.Text) || s_reserved.Contains(token.Text))
        {
            Fail(Diagnostics.ReservedWordUsed, token, $"'{token.Text}' is a reserved word and cannot be used as a name.");
        }

        return (token.Text, SpanOf(token));
    }

    // ---- module ------------------------------------------------------------------------------------------------------------

    private ModuleNode ParseModule()
    {
        var module = new ModuleNode();
        while (AtWord("enable") || AtWord("requires") || AtWord("diagnostic"))
        {
            module.Directives.Add(ParseDirective());
        }

        while (!At(TokenKind.EndOfFile))
        {
            if (At(TokenKind.Semi))
            {
                Next();
                continue;
            }

            module.Declarations.Add(ParseGlobalDeclaration());
        }

        return module;
    }

    private DirectiveNode ParseDirective()
    {
        var start = Next();
        var names = new List<string>();
        var spans = new List<SourceSpan>();
        if (start.Text == "diagnostic")
        {
            Expect(TokenKind.LParen, "(");
            var severity = ExpectDirectiveName();
            names.Add(severity.Text);
            spans.Add(SpanOf(severity));
            Expect(TokenKind.Comma, ",");
            var rule = ExpectDirectiveName();
            var ruleText = rule.Text;
            if (At(TokenKind.Dot))
            {
                Next();
                ruleText += "." + ExpectDirectiveName().Text;
            }

            names.Add(ruleText);
            spans.Add(SpanOf(rule));
            if (At(TokenKind.Comma))
            {
                Next();
            }

            Expect(TokenKind.RParen, ")");
            Expect(TokenKind.Semi, ";");
        }
        else
        {
            while (true)
            {
                var name = ExpectDirectiveName();
                names.Add(name.Text);
                spans.Add(SpanOf(name));
                if (!At(TokenKind.Comma))
                {
                    break;
                }

                Next();
                if (At(TokenKind.Semi))
                {
                    break;
                }
            }

            Expect(TokenKind.Semi, ";");
        }

        return new DirectiveNode { Kind = start.Text, Names = names, NameSpans = spans, Span = SpanFrom(start) };
    }

    private Token ExpectDirectiveName()
    {
        if (!At(TokenKind.Ident))
        {
            Fail(Diagnostics.ExpectedIdentifier, Cur, $"Expected a name but found {Describe(Cur)}.");
        }

        return Next();
    }

    private List<AttributeNode> ParseAttributes()
    {
        var list = new List<AttributeNode>();
        while (At(TokenKind.At))
        {
            var at = Next();
            if (!At(TokenKind.Ident))
            {
                Fail(Diagnostics.ExpectedIdentifier, Cur, $"Expected an attribute name after '@' but found {Describe(Cur)}.");
            }

            var name = Next();
            if (!s_attributes.Contains(name.Text))
            {
                Fail(Diagnostics.UnknownAttribute, name, $"'@{name.Text}' is not a WGSL attribute.");
            }

            var args = new List<Expr>();
            if (At(TokenKind.LParen))
            {
                Next();
                while (true)
                {
                    args.Add(ParseExpression());
                    if (!At(TokenKind.Comma))
                    {
                        break;
                    }

                    Next();
                    if (At(TokenKind.RParen))
                    {
                        break;
                    }
                }

                Expect(TokenKind.RParen, ")");
            }

            list.Add(new AttributeNode { Name = name.Text, Args = args, Span = SpanFrom(at) });
        }

        return list;
    }

    private Stmt ParseGlobalDeclaration()
    {
        var start = Cur;
        var attributes = ParseAttributes();
        if (!At(TokenKind.Ident))
        {
            Fail(Diagnostics.ExpectedDeclaration, Cur, $"Expected a declaration but found {Describe(Cur)}.");
        }

        switch (Cur.Text)
        {
            case "struct":
                return ParseStruct(start, attributes);
            case "alias":
                return ParseAlias(start, attributes);
            case "fn":
                return ParseFunction(start, attributes);
            case "var":
            case "const":
            case "override":
                {
                    var decl = ParseVariableDeclaration(start, attributes);
                    Expect(TokenKind.Semi, ";");
                    return decl;
                }

            case "const_assert":
                {
                    var assert = ParseConstAssert(start);
                    return assert;
                }

            default:
                Fail(Diagnostics.ExpectedDeclaration, Cur, $"Expected a declaration (const, override, var, struct, alias, fn or const_assert) but found {Describe(Cur)}.");
                return null!;
        }
    }

    private ConstAssertStmt ParseConstAssert(Token start)
    {
        Next();
        var condition = ParseExpression();
        Expect(TokenKind.Semi, ";");
        return new ConstAssertStmt { Condition = condition, Span = SpanFrom(start) };
    }

    private StructDecl ParseStruct(Token start, List<AttributeNode> attributes)
    {
        Next();
        var (name, nameSpan) = ExpectDeclName();
        Expect(TokenKind.LBrace, "{");
        var members = new List<MemberDecl>();
        while (true)
        {
            var memberStart = Cur;
            var memberAttributes = ParseAttributes();
            var (memberName, _) = ExpectDeclName();
            Expect(TokenKind.Colon, ":");
            var type = ParseType();
            members.Add(new MemberDecl { Name = memberName, Type = type, Attributes = memberAttributes, Span = SpanFrom(memberStart) });
            if (!At(TokenKind.Comma))
            {
                break;
            }

            Next();
            if (At(TokenKind.RBrace))
            {
                break;
            }
        }

        Expect(TokenKind.RBrace, "}");
        return new StructDecl { Name = name, NameSpan = nameSpan, Members = members, Attributes = attributes, Span = SpanFrom(start) };
    }

    private AliasDecl ParseAlias(Token start, List<AttributeNode> attributes)
    {
        Next();
        var (name, nameSpan) = ExpectDeclName();
        Expect(TokenKind.Eq, "=");
        var type = ParseType();
        Expect(TokenKind.Semi, ";");
        return new AliasDecl { Name = name, NameSpan = nameSpan, Type = type, Attributes = attributes, Span = SpanFrom(start) };
    }

    private FunctionDecl ParseFunction(Token start, List<AttributeNode> attributes)
    {
        Next();
        var (name, nameSpan) = ExpectDeclName();
        Expect(TokenKind.LParen, "(");
        var parameters = new List<ParamDecl>();
        while (!At(TokenKind.RParen))
        {
            var paramStart = Cur;
            var paramAttributes = ParseAttributes();
            var (paramName, _) = ExpectDeclName();
            Expect(TokenKind.Colon, ":");
            var type = ParseType();
            parameters.Add(new ParamDecl { Name = paramName, Type = type, Attributes = paramAttributes, Span = SpanFrom(paramStart) });
            if (!At(TokenKind.Comma))
            {
                break;
            }

            Next();
        }

        Expect(TokenKind.RParen, ")");
        Expr? returnType = null;
        var returnAttributes = new List<AttributeNode>();
        if (At(TokenKind.Arrow))
        {
            Next();
            returnAttributes = ParseAttributes();
            returnType = ParseType();
        }

        var body = ParseBlock();
        return new FunctionDecl
        {
            Name = name,
            NameSpan = nameSpan,
            Params = parameters,
            ReturnType = returnType,
            ReturnAttributes = returnAttributes,
            Body = body,
            Attributes = attributes,
            Span = SpanFrom(start),
        };
    }

    /// <summary>Parses <c>var</c>, <c>let</c>, <c>const</c> or <c>override</c> up to but not including the semicolon.</summary>
    private VarDecl ParseVariableDeclaration(Token start, List<AttributeNode> attributes)
    {
        var keyword = Next();
        var kind = keyword.Text switch
        {
            "var" => DeclKind.Var,
            "let" => DeclKind.Let,
            "const" => DeclKind.Const,
            _ => DeclKind.Override,
        };

        Expr? addressSpace = null;
        Expr? accessMode = null;
        var hasTemplate = false;
        if (kind == DeclKind.Var && At(TokenKind.TemplateStart))
        {
            hasTemplate = true;
            var args = ParseTemplateArgs();
            if (args.Count > 2)
            {
                Fail(Diagnostics.InvalidTemplateList, keyword, "A 'var' template list takes an address space and an optional access mode.");
            }

            addressSpace = args[0];
            accessMode = args.Count > 1 ? args[1] : null;
        }

        var (name, nameSpan) = ExpectDeclName();
        Expr? type = null;
        if (At(TokenKind.Colon))
        {
            Next();
            type = ParseType();
        }

        Expr? init = null;
        if (At(TokenKind.Eq))
        {
            Next();
            init = ParseExpression();
        }
        else if (kind is DeclKind.Let or DeclKind.Const)
        {
            Expect(TokenKind.Eq, "=");
        }

        return new VarDecl
        {
            Kind = kind,
            Name = name,
            NameSpan = nameSpan,
            Type = type,
            Init = init,
            AddressSpace = addressSpace,
            AccessMode = accessMode,
            HasTemplate = hasTemplate,
            Attributes = attributes,
            Span = SpanFrom(start),
        };
    }

    private Expr ParseType()
    {
        if (!At(TokenKind.Ident) || s_keywords.Contains(Cur.Text))
        {
            Fail(Diagnostics.ExpectedType, Cur, $"Expected a type but found {Describe(Cur)}.");
        }

        var token = Next();
        if (s_reserved.Contains(token.Text))
        {
            Fail(Diagnostics.ReservedWordUsed, token, $"'{token.Text}' is a reserved word and cannot be used as a name.");
        }

        List<Expr>? args = null;
        if (At(TokenKind.TemplateStart))
        {
            args = ParseTemplateArgs();
        }

        return new IdentExpr { Name = token.Text, TemplateArgs = args, Span = SpanFrom(token) };
    }

    private List<Expr> ParseTemplateArgs()
    {
        var open = Expect(TokenKind.TemplateStart, "<");
        var args = new List<Expr>();
        while (!At(TokenKind.TemplateEnd))
        {
            args.Add(ParseExpression());
            if (!At(TokenKind.Comma))
            {
                break;
            }

            Next();
        }

        if (!At(TokenKind.TemplateEnd))
        {
            Fail(Diagnostics.InvalidTemplateList, Cur, $"Expected '>' to close the template list but found {Describe(Cur)}.");
        }

        Next();
        if (args.Count == 0)
        {
            Fail(Diagnostics.InvalidTemplateList, open, "A template list needs at least one argument.");
        }

        return args;
    }

    // ---- statements --------------------------------------------------------------------------------------------------------

    private BlockStmt ParseBlock()
    {
        var open = Expect(TokenKind.LBrace, "{");
        Enter();
        var body = new List<Stmt>();
        while (!At(TokenKind.RBrace))
        {
            if (At(TokenKind.EndOfFile))
            {
                Fail(Diagnostics.ExpectedToken, Cur, "Expected '}' but found the end of the file.");
            }

            var statement = ParseStatement();
            if (statement is not null)
            {
                body.Add(statement);
            }
        }

        Next();
        Leave();
        return new BlockStmt { Body = body, Span = SpanFrom(open) };
    }

    private Stmt? ParseStatement()
    {
        var start = Cur;
        var attributes = ParseAttributes();
        Stmt statement;
        if (At(TokenKind.LBrace))
        {
            statement = ParseBlock();
        }
        else if (At(TokenKind.Semi))
        {
            Next();
            return null;
        }
        else if (At(TokenKind.Ident) && s_keywords.Contains(Cur.Text))
        {
            statement = ParseKeywordStatement(start);
        }
        else if (At(TokenKind.Ident) || At(TokenKind.Underscore) || Cur.Kind is TokenKind.LParen or TokenKind.Star or TokenKind.Amp or TokenKind.AmpAmp)
        {
            statement = ParseSimpleStatement(start);
            Expect(TokenKind.Semi, ";");
        }
        else
        {
            Fail(Diagnostics.ExpectedStatement, Cur, $"Expected a statement but found {Describe(Cur)}.");
            return null;
        }

        if (attributes.Count > 0)
        {
            statement.Attributes.AddRange(attributes);
        }

        return statement;
    }

    private Stmt ParseKeywordStatement(Token start)
    {
        switch (Cur.Text)
        {
            case "return":
                {
                    Next();
                    Expr? value = null;
                    if (!At(TokenKind.Semi))
                    {
                        value = ParseExpression();
                    }

                    Expect(TokenKind.Semi, ";");
                    return new ReturnStmt { Value = value, Span = SpanFrom(start) };
                }

            case "if":
                return ParseIf(start);
            case "switch":
                return ParseSwitch(start);
            case "loop":
                return ParseLoop(start);
            case "for":
                return ParseFor(start);
            case "while":
                {
                    Next();
                    var condition = ParseExpression();
                    var body = ParseAttributedBlock();
                    return new WhileStmt { Condition = condition, Body = body, Span = SpanFrom(start) };
                }

            case "break":
                {
                    Next();
                    if (AtWord("if"))
                    {
                        Next();
                        var condition = ParseExpression();
                        Expect(TokenKind.Semi, ";");
                        return new BreakIfStmt { Condition = condition, Span = SpanFrom(start) };
                    }

                    Expect(TokenKind.Semi, ";");
                    return new BreakStmt { Span = SpanFrom(start) };
                }

            case "continue":
                Next();
                Expect(TokenKind.Semi, ";");
                return new ContinueStmt { Span = SpanFrom(start) };
            case "discard":
                Next();
                Expect(TokenKind.Semi, ";");
                return new DiscardStmt { Span = SpanFrom(start) };
            case "const_assert":
                return ParseConstAssert(start);
            case "let":
            case "const":
            case "var":
                {
                    var decl = ParseVariableDeclaration(start, []);
                    Expect(TokenKind.Semi, ";");
                    return decl;
                }

            default:
                Fail(Diagnostics.ExpectedStatement, Cur, $"Expected a statement but found '{Cur.Text}'.");
                return null!;
        }
    }

    private BlockStmt ParseAttributedBlock()
    {
        var attributes = ParseAttributes();
        var block = ParseBlock();
        block.Attributes.AddRange(attributes);
        return block;
    }

    private IfStmt ParseIf(Token start)
    {
        Next();
        var condition = ParseExpression();
        var then = ParseAttributedBlock();
        Stmt? otherwise = null;
        if (AtWord("else"))
        {
            Next();
            if (AtWord("if"))
            {
                otherwise = ParseIf(Cur);
            }
            else
            {
                otherwise = ParseAttributedBlock();
            }
        }

        return new IfStmt { Condition = condition, Then = then, Else = otherwise, Span = SpanFrom(start) };
    }

    private SwitchStmt ParseSwitch(Token start)
    {
        Next();
        var selector = ParseExpression();
        var attributes = ParseAttributes();
        Expect(TokenKind.LBrace, "{");
        Enter();
        var clauses = new List<SwitchClause>();
        while (!At(TokenKind.RBrace))
        {
            var clauseStart = Cur;
            var selectors = new List<Expr?>();
            if (AtWord("default"))
            {
                Next();
                selectors.Add(null);
            }
            else if (AtWord("case"))
            {
                Next();
                while (true)
                {
                    if (AtWord("default"))
                    {
                        Next();
                        selectors.Add(null);
                    }
                    else
                    {
                        selectors.Add(ParseExpression());
                    }

                    if (!At(TokenKind.Comma))
                    {
                        break;
                    }

                    Next();
                    if (At(TokenKind.Colon) || At(TokenKind.LBrace))
                    {
                        break;
                    }
                }
            }
            else
            {
                Fail(Diagnostics.ExpectedToken, Cur, $"Expected 'case', 'default' or '}}' but found {Describe(Cur)}.");
            }

            if (At(TokenKind.Colon))
            {
                Next();
            }

            var body = ParseAttributedBlock();
            clauses.Add(new SwitchClause { Selectors = selectors, Body = body, Span = SpanFrom(clauseStart) });
        }

        Next();
        Leave();
        return new SwitchStmt { Selector = selector, Clauses = clauses, Span = SpanFrom(start) }.WithAttributes(attributes);
    }

    private LoopStmt ParseLoop(Token start)
    {
        Next();
        var attributes = ParseAttributes();
        var open = Expect(TokenKind.LBrace, "{");
        Enter();
        var body = new List<Stmt>();
        BlockStmt? continuing = null;
        while (!At(TokenKind.RBrace))
        {
            if (At(TokenKind.EndOfFile))
            {
                Fail(Diagnostics.ExpectedToken, Cur, "Expected '}' but found the end of the file.");
            }

            if (AtWord("continuing"))
            {
                Next();
                continuing = ParseAttributedBlock();
                if (!At(TokenKind.RBrace))
                {
                    Fail(Diagnostics.ExpectedToken, Cur, $"Expected '}}' after the continuing block but found {Describe(Cur)}.");
                }

                break;
            }

            var statement = ParseStatement();
            if (statement is not null)
            {
                body.Add(statement);
            }
        }

        Next();
        Leave();
        var block = new BlockStmt { Body = body, Span = SpanFrom(open) };
        var loop = new LoopStmt { Body = block, Continuing = continuing, Span = SpanFrom(start) };
        loop.Attributes.AddRange(attributes);
        return loop;
    }

    private ForStmt ParseFor(Token start)
    {
        Next();
        Expect(TokenKind.LParen, "(");
        Stmt? init = null;
        if (!At(TokenKind.Semi))
        {
            var initStart = Cur;
            init = AtWord("let") || AtWord("var") || AtWord("const") ? ParseVariableDeclaration(initStart, []) : ParseSimpleStatement(initStart);
        }

        Expect(TokenKind.Semi, ";");
        Expr? condition = null;
        if (!At(TokenKind.Semi))
        {
            condition = ParseExpression();
        }

        Expect(TokenKind.Semi, ";");
        Stmt? update = null;
        if (!At(TokenKind.RParen))
        {
            update = ParseSimpleStatement(Cur);
        }

        Expect(TokenKind.RParen, ")");
        var body = ParseAttributedBlock();
        return new ForStmt { Init = init, Condition = condition, Update = update, Body = body, Span = SpanFrom(start) };
    }

    private static bool IsAssignOp(TokenKind kind) => kind is TokenKind.Eq or TokenKind.PlusEq or TokenKind.MinusEq or TokenKind.StarEq or TokenKind.SlashEq
        or TokenKind.PercentEq or TokenKind.AmpEq or TokenKind.PipeEq or TokenKind.CaretEq or TokenKind.GtGtEq or TokenKind.LtLtEq;

    /// <summary>An assignment, increment, decrement or function call statement, without its semicolon.</summary>
    private Stmt ParseSimpleStatement(Token start)
    {
        if (At(TokenKind.Underscore))
        {
            Next();
            Expect(TokenKind.Eq, "=");
            var value = ParseExpression();
            return new AssignStmt { Target = null, Op = TokenKind.Eq, Value = value, Span = SpanFrom(start) };
        }

        if (At(TokenKind.Ident) && s_keywords.Contains(Cur.Text))
        {
            Fail(Diagnostics.ExpectedStatement, Cur, $"Expected a statement but found '{Cur.Text}'.");
        }

        var target = ParseUnary();
        if (IsAssignOp(Cur.Kind))
        {
            var op = Next().Kind;
            var value = ParseExpression();
            return new AssignStmt { Target = target, Op = op, Value = value, Span = SpanFrom(start) };
        }

        if (Cur.Kind is TokenKind.PlusPlus or TokenKind.MinusMinus)
        {
            var increment = Next().Kind == TokenKind.PlusPlus;
            return new IncDecStmt { Target = target, Increment = increment, Span = SpanFrom(start) };
        }

        if (target is CallExpr call)
        {
            return new CallStmt { Call = call, Span = SpanFrom(start) };
        }

        Fail(Diagnostics.ExpectedToken, Cur, $"Expected '=' or a function call to make a statement but found {Describe(Cur)}.");
        return null!;
    }

    // ---- expressions -------------------------------------------------------------------------------------------------------

    private Expr ParseExpression()
    {
        Enter();
        var first = ParseUnary();
        Expr result;
        if (Cur.Kind is TokenKind.Amp or TokenKind.Pipe or TokenKind.Caret)
        {
            var op = Cur.Kind;
            var left = first;
            while (Cur.Kind == op)
            {
                Next();
                var right = ParseUnary();
                left = Binary(op, left, right, first);
            }

            if (Cur.Kind is TokenKind.Amp or TokenKind.Pipe or TokenKind.Caret)
            {
                Fail(Diagnostics.MixedBinaryOperators, Cur, $"'{Cur.Text}' cannot be chained with '{(op == TokenKind.Amp ? "&" : op == TokenKind.Pipe ? "|" : "^")}' without parentheses.");
            }

            result = left;
        }
        else
        {
            var left = ParseRelationalFrom(first);
            if (Cur.Kind is TokenKind.AmpAmp or TokenKind.PipePipe)
            {
                var op = Cur.Kind;
                while (Cur.Kind == op)
                {
                    Next();
                    var right = ParseRelationalFrom(ParseUnary());
                    left = Binary(op, left, right, first);
                }

                if (Cur.Kind is TokenKind.AmpAmp or TokenKind.PipePipe)
                {
                    Fail(Diagnostics.MixedBinaryOperators, Cur, "'&&' and '||' cannot be mixed without parentheses.");
                }
            }

            result = left;
        }

        Leave();
        return result;
    }

    private static bool IsRelational(TokenKind kind) => kind is TokenKind.Lt or TokenKind.Gt or TokenKind.LtEq or TokenKind.GtEq or TokenKind.EqEq or TokenKind.BangEq;

    private Expr ParseRelationalFrom(Expr first)
    {
        var left = ParseShiftFrom(first);
        if (IsRelational(Cur.Kind))
        {
            var opToken = Next();
            var right = ParseShiftFrom(ParseUnary());
            left = Binary(opToken.Kind, left, right, first);
            if (IsRelational(Cur.Kind))
            {
                Fail(Diagnostics.MixedBinaryOperators, Cur, $"'{opToken.Text}' and '{Cur.Text}' cannot be chained without parentheses.");
            }
        }

        return left;
    }

    private Expr ParseShiftFrom(Expr first)
    {
        if (Cur.Kind is TokenKind.LtLt or TokenKind.GtGt)
        {
            var op = Next().Kind;
            var right = ParseUnary();
            return Binary(op, first, right, first);
        }

        var left = ParseMultiplicativeFrom(first);
        while (Cur.Kind is TokenKind.Plus or TokenKind.Minus)
        {
            var op = Next().Kind;
            var right = ParseMultiplicativeFrom(ParseUnary());
            left = Binary(op, left, right, first);
        }

        return left;
    }

    private Expr ParseMultiplicativeFrom(Expr first)
    {
        var left = first;
        while (Cur.Kind is TokenKind.Star or TokenKind.Slash or TokenKind.Percent)
        {
            var op = Next().Kind;
            var right = ParseUnary();
            left = Binary(op, left, right, first);
        }

        return left;
    }

    private BinaryExpr Binary(TokenKind op, Expr left, Expr right, Expr first) =>
        new() { Op = op, Left = left, Right = right, Span = first.Span.To(right.Span) };

    private Expr ParseUnary()
    {
        var start = Cur;
        switch (Cur.Kind)
        {
            case TokenKind.Minus:
            case TokenKind.Bang:
            case TokenKind.Tilde:
            case TokenKind.Star:
            case TokenKind.Amp:
                {
                    Next();
                    Enter();
                    var operand = ParseUnary();
                    Leave();
                    return new UnaryExpr { Op = start.Kind, Operand = operand, Span = SpanFrom(start) };
                }

            case TokenKind.AmpAmp:
                {
                    Next();
                    Enter();
                    var operand = ParseUnary();
                    Leave();
                    var inner = new UnaryExpr { Op = TokenKind.Amp, Operand = operand, Span = SpanFrom(start) };
                    return new UnaryExpr { Op = TokenKind.Amp, Operand = inner, Span = SpanFrom(start) };
                }

            default:
                return ParsePostfix(ParsePrimary());
        }
    }

    private Expr ParsePostfix(Expr expr)
    {
        while (true)
        {
            if (At(TokenKind.Dot))
            {
                Next();
                if (!At(TokenKind.Ident) || s_keywords.Contains(Cur.Text))
                {
                    Fail(Diagnostics.ExpectedIdentifier, Cur, $"Expected a member name after '.' but found {Describe(Cur)}.");
                }

                var member = Next();
                expr = new MemberExpr { Base = expr, Member = member.Text, MemberSpan = SpanOf(member), Span = expr.Span.To(SpanOf(member)) };
            }
            else if (At(TokenKind.LBracket))
            {
                Next();
                Enter();
                var index = ParseExpression();
                Leave();
                var close = Expect(TokenKind.RBracket, "]");
                expr = new IndexExpr { Base = expr, Index = index, Span = expr.Span.To(SpanOf(close)) };
            }
            else
            {
                return expr;
            }
        }
    }

    private Expr ParsePrimary()
    {
        var token = Cur;
        switch (token.Kind)
        {
            case TokenKind.IntLiteral:
                Next();
                return ParseIntLiteral(token);
            case TokenKind.FloatLiteral:
                Next();
                return ParseFloatLiteral(token);
            case TokenKind.LParen:
                {
                    Next();
                    Enter();
                    var inner = ParseExpression();
                    Leave();
                    Expect(TokenKind.RParen, ")");
                    return new ParenExpr { Inner = inner, Span = SpanFrom(token) };
                }

            case TokenKind.Ident:
                {
                    if (token.Text is "true" or "false")
                    {
                        Next();
                        return new BoolLiteral { Value = token.Text == "true", Span = SpanOf(token) };
                    }

                    if (s_keywords.Contains(token.Text))
                    {
                        Fail(Diagnostics.ExpectedExpression, token, $"Expected an expression but found the keyword '{token.Text}'.");
                    }

                    Next();
                    if (s_reserved.Contains(token.Text))
                    {
                        Fail(Diagnostics.ReservedWordUsed, token, $"'{token.Text}' is a reserved word and cannot be used as a name.");
                    }

                    List<Expr>? args = null;
                    if (At(TokenKind.TemplateStart))
                    {
                        args = ParseTemplateArgs();
                    }

                    var ident = new IdentExpr { Name = token.Text, TemplateArgs = args, Span = SpanFrom(token) };
                    if (!At(TokenKind.LParen))
                    {
                        return ident;
                    }

                    Next();
                    var callArgs = new List<Expr>();
                    Enter();
                    while (!At(TokenKind.RParen))
                    {
                        callArgs.Add(ParseExpression());
                        if (!At(TokenKind.Comma))
                        {
                            break;
                        }

                        Next();
                    }

                    Leave();
                    Expect(TokenKind.RParen, ")");
                    return new CallExpr { Callee = ident, Args = callArgs, Span = SpanFrom(token) };
                }

            default:
                Fail(Diagnostics.ExpectedExpression, token, $"Expected an expression but found {Describe(token)}.");
                return null!;
        }
    }

    // ---- literals ----------------------------------------------------------------------------------------------------------

    private IntLiteral ParseIntLiteral(Token token)
    {
        var text = token.Text;
        var suffix = '\0';
        if (text[^1] is 'i' or 'u')
        {
            suffix = text[^1];
            text = text[..^1];
        }

        var value = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? BigInteger.Parse("0" + text[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)
            : BigInteger.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);
        return new IntLiteral { Value = value, Suffix = suffix, Span = SpanOf(token) };
    }

    private FloatLiteral ParseFloatLiteral(Token token)
    {
        var text = token.Text;
        var hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        var suffix = '\0';
        if (text[^1] is 'f' or 'h' && (!hex || text.Contains('p') || text.Contains('P')))
        {
            suffix = text[^1];
            text = text[..^1];
        }

        double value;
        if (hex)
        {
            value = ParseHexFloat(text[2..]);
        }
        else
        {
            value = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        return new FloatLiteral { Value = value, Suffix = suffix, Span = SpanOf(token) };
    }

    private static double ParseHexFloat(string text)
    {
        var exponent = 0;
        var pIndex = text.IndexOfAny(['p', 'P']);
        var mantissa = text;
        if (pIndex >= 0)
        {
            mantissa = text[..pIndex];
            exponent = int.Parse(text[(pIndex + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        }

        var dot = mantissa.IndexOf('.');
        var fractionDigits = 0;
        if (dot >= 0)
        {
            fractionDigits = mantissa.Length - dot - 1;
            mantissa = mantissa.Remove(dot, 1);
        }

        if (mantissa.Length == 0)
        {
            mantissa = "0";
        }

        var integer = BigInteger.Parse("0" + mantissa, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        return Math.ScaleB((double)integer, exponent - (4 * fractionDigits));
    }
}

internal static class StmtExtensions
{
    public static T WithAttributes<T>(this T statement, List<AttributeNode> attributes)
        where T : Stmt
    {
        statement.Attributes.AddRange(attributes);
        return statement;
    }
}

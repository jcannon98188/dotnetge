using System.Collections.Generic;

namespace DotNetGE.Shaders.Compiler;

/// <summary>The parse tree of a WGSL module. Types are expressions here (a template-elaborated identifier); the checker tells them apart.</summary>
internal abstract class Node
{
    public SourceSpan Span { get; init; }
}

internal sealed class AttributeNode : Node
{
    public required string Name { get; init; }
    public required List<Expr> Args { get; init; }
}

// ---- expressions -----------------------------------------------------------------------------------------------------------

internal abstract class Expr : Node
{
}

internal sealed class BoolLiteral : Expr
{
    public bool Value { get; init; }
}

/// <summary>An integer literal; <see cref="Suffix"/> is 'i', 'u' or '\0' (abstract).</summary>
internal sealed class IntLiteral : Expr
{
    public System.Numerics.BigInteger Value { get; init; }
    public char Suffix { get; init; }
}

/// <summary>A floating point literal; <see cref="Suffix"/> is 'f', 'h' or '\0' (abstract). <see cref="Value"/> is the exact decimal or hex value rounded to double.</summary>
internal sealed class FloatLiteral : Expr
{
    public double Value { get; init; }
    public char Suffix { get; init; }
}

/// <summary>An identifier, optionally with a template list: <c>x</c>, <c>vec3&lt;f32&gt;</c>, <c>array&lt;f32, 4&gt;</c>.</summary>
internal sealed class IdentExpr : Expr
{
    public required string Name { get; init; }
    public List<Expr>? TemplateArgs { get; init; }
}

internal sealed class CallExpr : Expr
{
    public required IdentExpr Callee { get; init; }
    public required List<Expr> Args { get; init; }
}

internal sealed class MemberExpr : Expr
{
    public required Expr Base { get; init; }
    public required string Member { get; init; }
    public SourceSpan MemberSpan { get; init; }
}

internal sealed class IndexExpr : Expr
{
    public required Expr Base { get; init; }
    public required Expr Index { get; init; }
}

internal sealed class UnaryExpr : Expr
{
    public required TokenKind Op { get; init; }
    public required Expr Operand { get; init; }
}

internal sealed class BinaryExpr : Expr
{
    public required TokenKind Op { get; init; }
    public required Expr Left { get; init; }
    public required Expr Right { get; init; }
}

/// <summary>A parenthesised expression; kept so lvalue and attribute checks can tell <c>(a)</c> from <c>a</c>.</summary>
internal sealed class ParenExpr : Expr
{
    public required Expr Inner { get; init; }
}

// ---- statements ------------------------------------------------------------------------------------------------------------

internal abstract class Stmt : Node
{
    public List<AttributeNode> Attributes { get; init; } = [];
}

internal sealed class BlockStmt : Stmt
{
    public required List<Stmt> Body { get; init; }
}

internal enum DeclKind
{
    Let,
    Const,
    Var,
    Override,
}

/// <summary>A <c>let</c>, <c>const</c>, <c>var</c> or <c>override</c> declaration, module scope or function scope.</summary>
internal sealed class VarDecl : Stmt
{
    public required DeclKind Kind { get; init; }
    public required string Name { get; init; }
    public SourceSpan NameSpan { get; init; }
    public Expr? Type { get; init; }
    public Expr? Init { get; init; }
    public Expr? AddressSpace { get; init; }
    public Expr? AccessMode { get; init; }
    public bool HasTemplate { get; init; }
}

internal sealed class AssignStmt : Stmt
{
    /// <summary>The target, or <c>null</c> for the phony assignment <c>_ = e;</c>.</summary>
    public Expr? Target { get; init; }
    public required TokenKind Op { get; init; }
    public required Expr Value { get; init; }
}

internal sealed class IncDecStmt : Stmt
{
    public required Expr Target { get; init; }
    public bool Increment { get; init; }
}

internal sealed class CallStmt : Stmt
{
    public required CallExpr Call { get; init; }
}

internal sealed class IfStmt : Stmt
{
    public required Expr Condition { get; init; }
    public required BlockStmt Then { get; init; }
    public Stmt? Else { get; init; }
}

internal sealed class SwitchClause : Node
{
    /// <summary>The selector expressions; <c>null</c> entries stand for <c>default</c>.</summary>
    public required List<Expr?> Selectors { get; init; }
    public required BlockStmt Body { get; init; }
}

internal sealed class SwitchStmt : Stmt
{
    public required Expr Selector { get; init; }
    public required List<SwitchClause> Clauses { get; init; }
}

internal sealed class LoopStmt : Stmt
{
    public required BlockStmt Body { get; init; }
    public BlockStmt? Continuing { get; init; }
}

internal sealed class ForStmt : Stmt
{
    public Stmt? Init { get; init; }
    public Expr? Condition { get; init; }
    public Stmt? Update { get; init; }
    public required BlockStmt Body { get; init; }
}

internal sealed class WhileStmt : Stmt
{
    public required Expr Condition { get; init; }
    public required BlockStmt Body { get; init; }
}

internal sealed class BreakStmt : Stmt
{
}

internal sealed class BreakIfStmt : Stmt
{
    public required Expr Condition { get; init; }
}

internal sealed class ContinueStmt : Stmt
{
}

internal sealed class ReturnStmt : Stmt
{
    public Expr? Value { get; init; }
}

internal sealed class DiscardStmt : Stmt
{
}

internal sealed class ConstAssertStmt : Stmt
{
    public required Expr Condition { get; init; }
}

// ---- module scope ----------------------------------------------------------------------------------------------------------

internal sealed class MemberDecl : Node
{
    public required string Name { get; init; }
    public required Expr Type { get; init; }
    public required List<AttributeNode> Attributes { get; init; }
}

internal sealed class StructDecl : Stmt
{
    public required string Name { get; init; }
    public SourceSpan NameSpan { get; init; }
    public required List<MemberDecl> Members { get; init; }
}

internal sealed class AliasDecl : Stmt
{
    public required string Name { get; init; }
    public SourceSpan NameSpan { get; init; }
    public required Expr Type { get; init; }
}

internal sealed class ParamDecl : Node
{
    public required string Name { get; init; }
    public required Expr Type { get; init; }
    public required List<AttributeNode> Attributes { get; init; }
}

internal sealed class FunctionDecl : Stmt
{
    public required string Name { get; init; }
    public SourceSpan NameSpan { get; init; }
    public required List<ParamDecl> Params { get; init; }
    public Expr? ReturnType { get; init; }
    public List<AttributeNode> ReturnAttributes { get; init; } = [];
    public required BlockStmt Body { get; init; }
}

internal sealed class DirectiveNode : Node
{
    /// <summary>"enable", "requires" or "diagnostic".</summary>
    public required string Kind { get; init; }
    public required List<string> Names { get; init; }
    public List<SourceSpan> NameSpans { get; init; } = [];
}

internal sealed class ModuleNode
{
    public List<DirectiveNode> Directives { get; } = [];
    public List<Stmt> Declarations { get; } = [];
}

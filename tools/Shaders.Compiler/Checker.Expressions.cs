using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace DotNetGE.Shaders.Compiler;

internal sealed partial class Checker
{
    // ---- helpers -----------------------------------------------------------------------------------------------------------

    private static IrConstant MakeConst(IrType type, ConstValue value, SourceSpan span) => new() { Type = type, Span = span, Constant = value, IsOverrideExpression = true };

    private static IrExpr Load(IrExpr r) => r.Type is ReferenceType rt ? new IrLoad(r) { Type = rt.Store, Span = r.Span } : r;

    /// <summary>Checks an expression and applies the load rule: a reference is read to its store type.</summary>
    private IrExpr? CheckValue(Expr e, Scope? scope)
    {
        var raw = CheckRaw(e, scope);
        if (raw is null)
        {
            return null;
        }

        if (raw.Type is VoidType)
        {
            Err(Diagnostics.TypeMismatch, e.Span, "A call that returns no value cannot be used as a value.");
            return null;
        }

        return Load(raw);
    }

    private List<IrExpr>? CheckArguments(IEnumerable<Expr> expressions, Scope? scope)
    {
        var list = new List<IrExpr>();
        var failed = false;
        foreach (var expression in expressions)
        {
            var value = CheckValue(expression, scope);
            if (value is null)
            {
                failed = true;
            }
            else
            {
                list.Add(value);
            }
        }

        return failed ? null : list;
    }

    private IrExpr? ConvertTo(IrExpr expr, IrType target, SourceSpan span, string what, DiagnosticDescriptor? code = null)
    {
        if (expr.Type.Key == target.Key)
        {
            return expr;
        }

        if (Types.ConversionRank(expr.Type, target) is null)
        {
            Err(code ?? Diagnostics.TypeMismatch, span, $"A value of type '{expr.Type}' cannot be used as the {what}, which needs '{target}'.");
            return null;
        }

        if (expr.Constant is { } constant)
        {
            var converted = _eval.Convert(constant, target, span, false);
            return converted is null ? null : MakeConst(target, converted, expr.Span);
        }

        return new IrConversion(expr) { Type = target, Span = expr.Span, IsOverrideExpression = expr.IsOverrideExpression };
    }

    private IrExpr? Concretize(IrExpr expr, SourceSpan span) => Types.IsAbstract(expr.Type) ? ConvertTo(expr, Types.Concretize(expr.Type), span, "value") : expr;

    private static ScalarType? Unify(ScalarType a, ScalarType b)
    {
        if (a.Kind == b.Kind)
        {
            return a;
        }

        if (a.IsAbstract && b.IsAbstract)
        {
            return a.IsFloat ? a : b;
        }

        if (a.IsAbstract && Types.ConversionRank(a, b) is not null)
        {
            return b;
        }

        if (b.IsAbstract && Types.ConversionRank(b, a) is not null)
        {
            return a;
        }

        return null;
    }

    private static IrType? UnifyTypes(IrType a, IrType b)
    {
        if (a.Key == b.Key)
        {
            return a;
        }

        if (Types.ConversionRank(a, b) is not null)
        {
            return b;
        }

        if (Types.ConversionRank(b, a) is not null)
        {
            return a;
        }

        return null;
    }

    private static IrType WithElement(IrType shape, ScalarType element) => shape switch
    {
        VectorType v => Types.Vec(v.Size, element),
        MatrixType m => Types.Mat(m.Columns, m.Rows, element),
        _ => element,
    };

    private static IrOperator ToIrOperator(TokenKind op) => op switch
    {
        TokenKind.Plus => IrOperator.Add,
        TokenKind.Minus => IrOperator.Subtract,
        TokenKind.Star => IrOperator.Multiply,
        TokenKind.Slash => IrOperator.Divide,
        TokenKind.Percent => IrOperator.Remainder,
        TokenKind.Amp => IrOperator.And,
        TokenKind.Pipe => IrOperator.Or,
        TokenKind.Caret => IrOperator.Xor,
        TokenKind.LtLt => IrOperator.ShiftLeft,
        TokenKind.GtGt => IrOperator.ShiftRight,
        TokenKind.EqEq => IrOperator.Equal,
        TokenKind.BangEq => IrOperator.NotEqual,
        TokenKind.Lt => IrOperator.Less,
        TokenKind.LtEq => IrOperator.LessEqual,
        TokenKind.Gt => IrOperator.Greater,
        TokenKind.GtEq => IrOperator.GreaterEqual,
        TokenKind.AmpAmp => IrOperator.LogicalAnd,
        _ => IrOperator.LogicalOr,
    };

    private static string OperatorText(TokenKind op) => op switch
    {
        TokenKind.Plus => "+",
        TokenKind.Minus => "-",
        TokenKind.Star => "*",
        TokenKind.Slash => "/",
        TokenKind.Percent => "%",
        TokenKind.Amp => "&",
        TokenKind.Pipe => "|",
        TokenKind.Caret => "^",
        TokenKind.LtLt => "<<",
        TokenKind.GtGt => ">>",
        TokenKind.EqEq => "==",
        TokenKind.BangEq => "!=",
        TokenKind.Lt => "<",
        TokenKind.LtEq => "<=",
        TokenKind.Gt => ">",
        TokenKind.GtEq => ">=",
        TokenKind.AmpAmp => "&&",
        TokenKind.PipePipe => "||",
        TokenKind.Bang => "!",
        TokenKind.Tilde => "~",
        _ => op.ToString(),
    };

    // ---- expressions -------------------------------------------------------------------------------------------------------

    private IrExpr? CheckRaw(Expr e, Scope? scope)
    {
        switch (e)
        {
            case ParenExpr p:
                return CheckRaw(p.Inner, scope);
            case BoolLiteral b:
                return MakeConst(ScalarType.Bool, ConstValue.FromBool(b.Value), e.Span);
            case IntLiteral i:
                return CheckIntLiteral(i);
            case FloatLiteral f:
                return CheckFloatLiteral(f);
            case IdentExpr id:
                return CheckIdent(id, scope);
            case CallExpr call:
                return CheckCall(call, scope);
            case MemberExpr m:
                return CheckMember(m, scope);
            case IndexExpr ix:
                return CheckIndex(ix, scope);
            case UnaryExpr u:
                return CheckUnary(u, scope);
            case BinaryExpr bin:
                return CheckBinary(bin, scope);
            default:
                Err(Diagnostics.ExpectedExpression, e.Span, "Expected an expression.");
                return null;
        }
    }

    private IrExpr? CheckIntLiteral(IntLiteral literal)
    {
        var value = literal.Value;
        switch (literal.Suffix)
        {
            case 'i':
                if (value > int.MaxValue)
                {
                    Err(Diagnostics.ValueOutOfRange, literal.Span, $"The literal {value}i does not fit in i32.");
                    return null;
                }

                return MakeConst(ScalarType.I32, ConstValue.FromInt(ScalarType.I32, (long)value), literal.Span);
            case 'u':
                if (value > uint.MaxValue)
                {
                    Err(Diagnostics.ValueOutOfRange, literal.Span, $"The literal {value}u does not fit in u32.");
                    return null;
                }

                return MakeConst(ScalarType.U32, ConstValue.FromInt(ScalarType.U32, (long)value), literal.Span);
            default:
                if (value > long.MaxValue)
                {
                    Err(Diagnostics.ValueOutOfRange, literal.Span, $"The literal {value} does not fit in an abstract integer (64 bits).");
                    return null;
                }

                return MakeConst(ScalarType.AbstractInt, ConstValue.FromInt(ScalarType.AbstractInt, (long)value), literal.Span);
        }
    }

    private IrExpr? CheckFloatLiteral(FloatLiteral literal)
    {
        switch (literal.Suffix)
        {
            case 'f':
                {
                    var rounded = ConstEvaluator.Round(ScalarKind.F32, literal.Value);
                    if (double.IsInfinity(rounded))
                    {
                        Err(Diagnostics.ValueOutOfRange, literal.Span, "The literal does not fit in f32.");
                        return null;
                    }

                    return MakeConst(ScalarType.F32, ConstValue.FromFloat(ScalarType.F32, rounded), literal.Span);
                }

            case 'h':
                {
                    if (!_extensions.Contains("f16"))
                    {
                        Err(Diagnostics.ExtensionNotEnabled, literal.Span, "Using f16 requires 'enable f16;'.");
                        return null;
                    }

                    var rounded = ConstEvaluator.Round(ScalarKind.F16, literal.Value);
                    if (double.IsInfinity(rounded))
                    {
                        Err(Diagnostics.ValueOutOfRange, literal.Span, "The literal does not fit in f16.");
                        return null;
                    }

                    return MakeConst(ScalarType.F16, ConstValue.FromFloat(ScalarType.F16, rounded), literal.Span);
                }

            default:
                if (double.IsInfinity(literal.Value) || double.IsNaN(literal.Value))
                {
                    Err(Diagnostics.ValueOutOfRange, literal.Span, "The literal does not fit in an abstract float (64 bits).");
                    return null;
                }

                return MakeConst(ScalarType.AbstractFloat, ConstValue.FromFloat(ScalarType.AbstractFloat, literal.Value), literal.Span);
        }
    }

    private bool IsPredeclaredName(string name) =>
        ScalarByName(name) is not null || s_vectorAliases.ContainsKey(name) || name is "vec2" or "vec3" or "vec4" or "array" or "atomic" or "ptr" or "sampler" or "sampler_comparison" ||
        name.StartsWith("texture_", StringComparison.Ordinal) || TryParseMatrixName(name, out _, out _, out _);

    private IrExpr VariableRef(IrVariable variable, SourceSpan span)
    {
        switch (variable.Kind)
        {
            case VariableKind.LocalVar:
                return new IrVariableRef(variable) { Type = Types.Ref(AddressSpace.Function, variable.Type, AccessMode.ReadWrite), Span = span };
            case VariableKind.GlobalVar:
                _fn?.GlobalsUsed.Add(variable);
                return new IrVariableRef(variable) { Type = Types.Ref(variable.Space, variable.Type, variable.Access), Span = span };
            case VariableKind.Const:
                return new IrVariableRef(variable) { Type = variable.Type, Span = span, Constant = variable.Value, IsOverrideExpression = true };
            case VariableKind.Override:
                return new IrVariableRef(variable) { Type = variable.Type, Span = span, IsOverrideExpression = true };
            default:
                return new IrVariableRef(variable) { Type = variable.Type, Span = span };
        }
    }

    private IrExpr? CheckIdent(IdentExpr id, Scope? scope)
    {
        var found = Find(id.Name, scope);
        if (found.Local is not null && id.TemplateArgs is null)
        {
            return VariableRef(found.Local, id.Span);
        }

        if (found.Global is { } global && id.TemplateArgs is null)
        {
            switch (global.Kind)
            {
                case GlobalKind.Const:
                case GlobalKind.Override:
                case GlobalKind.Var:
                    {
                        ResolveGlobal(global);
                        return global.Variable is null ? null : VariableRef(global.Variable, id.Span);
                    }

                default:
                    Err(Diagnostics.NotAValue, id.Span, $"'{id.Name}' is a {(global.Kind == GlobalKind.Function ? "function" : "type")}, not a value.");
                    return null;
            }
        }

        if (found.Local is null && found.Global is null && !IsPredeclaredName(id.Name) && !Builtins.IsBuiltin(id.Name))
        {
            Err(Diagnostics.UndefinedName, id.Span, $"'{id.Name}' is not declared.");
            return null;
        }

        Err(Diagnostics.NotAValue, id.Span, $"'{id.Name}' is not a value.");
        return null;
    }

    // ---- member, index, swizzle --------------------------------------------------------------------------------------------

    /// <summary>Checks the base of a member or index access: references stay references, pointers are followed, values stay values.</summary>
    private IrExpr? CheckBase(Expr e, Scope? scope)
    {
        var raw = CheckRaw(e, scope);
        if (raw is null)
        {
            return null;
        }

        if (raw.Type is VoidType)
        {
            Err(Diagnostics.TypeMismatch, e.Span, "A call that returns no value cannot be used as a value.");
            return null;
        }

        if (raw.Type is PointerType pointer)
        {
            return new IrDeref(raw) { Type = Types.Ref(pointer.Space, pointer.Store, pointer.Access), Span = raw.Span };
        }

        return raw;
    }

    private static bool TrySwizzle(string text, int size, out int[] components)
    {
        components = [];
        if (text.Length is < 1 or > 4)
        {
            return false;
        }

        var set = text[0] is 'x' or 'y' or 'z' or 'w' ? "xyzw" : text[0] is 'r' or 'g' or 'b' or 'a' ? "rgba" : null;
        if (set is null)
        {
            return false;
        }

        var result = new int[text.Length];
        for (var i = 0; i < text.Length; i++)
        {
            var index = set.IndexOf(text[i], StringComparison.Ordinal);
            if (index < 0 || index >= size)
            {
                return false;
            }

            result[i] = index;
        }

        components = result;
        return true;
    }

    private IrExpr? CheckMember(MemberExpr member, Scope? scope)
    {
        var baseExpr = CheckBase(member.Base, scope);
        if (baseExpr is null)
        {
            return null;
        }

        var reference = baseExpr.Type as ReferenceType;
        var type = reference is null ? baseExpr.Type : reference.Store;
        switch (type)
        {
            case StructType structure:
                {
                    var found = structure.Members.FirstOrDefault(m => m.Name == member.Member);
                    if (found is null)
                    {
                        Err(Diagnostics.UnknownMember, member.MemberSpan, $"The structure '{structure.Name}' has no member '{member.Member}'.");
                        return null;
                    }

                    var resultType = reference is null ? found.Type : Types.Ref(reference.Space, found.Type, reference.Access);
                    var result = new IrMember(baseExpr, found) { Type = resultType, Span = member.Span, IsOverrideExpression = reference is null && baseExpr.IsOverrideExpression };
                    if (reference is null && baseExpr.Constant is { } constant)
                    {
                        result.Constant = ConstEvaluator.Select(constant, found.Index, found.Type);
                    }

                    return result;
                }

            case VectorType vector:
                {
                    if (!TrySwizzle(member.Member, vector.Size, out var components))
                    {
                        Err(Diagnostics.InvalidSwizzle, member.MemberSpan, $"'{member.Member}' is not a valid swizzle of '{vector}'.");
                        return null;
                    }

                    if (components.Length == 1)
                    {
                        IrType resultType = reference is null ? vector.Element : Types.Ref(reference.Space, vector.Element, reference.Access);
                        var single = new IrSwizzle(baseExpr, components) { Type = resultType, Span = member.Span, IsOverrideExpression = reference is null && baseExpr.IsOverrideExpression };
                        if (reference is null && baseExpr.Constant is { } c)
                        {
                            single.Constant = ConstEvaluator.Select(c, components[0], vector.Element);
                        }

                        return single;
                    }

                    var loaded = Load(baseExpr);
                    var multi = new IrSwizzle(loaded, components) { Type = Types.Vec(components.Length, vector.Element), Span = member.Span, IsOverrideExpression = loaded.IsOverrideExpression };
                    if (loaded.Constant is { } vc)
                    {
                        multi.Constant = vc.IsOpaque ? ConstValue.Opaque(multi.Type) : ConstValue.Composite(multi.Type, components.Select(i => ConstEvaluator.Select(vc, i, vector.Element)).ToList());
                    }

                    return multi;
                }

            default:
                Err(Diagnostics.UnknownMember, member.MemberSpan, $"A value of type '{type}' has no members.");
                return null;
        }
    }

    private IrExpr? CheckIndex(IndexExpr index, Scope? scope)
    {
        var baseExpr = CheckBase(index.Base, scope);
        var indexValue = CheckValue(index.Index, scope);
        if (baseExpr is null || indexValue is null)
        {
            return null;
        }

        if (indexValue.Type is not ScalarType { IsInteger: true })
        {
            Err(Diagnostics.TypeMismatch, index.Index.Span, $"An index must be an i32 or u32, not '{indexValue.Type}'.");
            return null;
        }

        if (indexValue.Type is ScalarType { IsAbstract: true })
        {
            var converted = ConvertTo(indexValue, ScalarType.I32, index.Index.Span, "index");
            if (converted is null)
            {
                return null;
            }

            indexValue = converted;
        }

        var reference = baseExpr.Type as ReferenceType;
        var type = reference is null ? baseExpr.Type : reference.Store;
        IrType element;
        int? count;
        switch (type)
        {
            case VectorType v:
                element = v.Element;
                count = v.Size;
                break;
            case MatrixType m:
                element = m.ColumnType;
                count = m.Columns;
                break;
            case ArrayType a:
                element = a.Element;
                count = a.Count;
                break;
            default:
                Err(Diagnostics.NotIndexable, index.Span, $"A value of type '{type}' cannot be indexed.");
                return null;
        }

        if (indexValue.Constant is { IsOpaque: false } constantIndex)
        {
            var n = constantIndex.Int;
            if (n < 0 || (count is not null && n >= count))
            {
                Err(Diagnostics.IndexOutOfBounds, index.Index.Span, $"The index {n} is outside the bounds of '{type}'.");
                return null;
            }
        }

        if (reference is null && Types.IsAbstract(type) && indexValue.Constant is null)
        {
            var concrete = Concretize(baseExpr, index.Base.Span);
            if (concrete is null)
            {
                return null;
            }

            baseExpr = concrete;
            type = concrete.Type;
            element = type switch
            {
                VectorType v2 => v2.Element,
                MatrixType m2 => m2.ColumnType,
                _ => ((ArrayType)type).Element,
            };
        }

        var resultType = reference is null ? element : Types.Ref(reference.Space, element, reference.Access);
        var result = new IrIndex(baseExpr, indexValue) { Type = resultType, Span = index.Span, IsOverrideExpression = reference is null && baseExpr.IsOverrideExpression && indexValue.IsOverrideExpression };
        if (reference is null && baseExpr.Constant is { } composite && indexValue.Constant is { } ic)
        {
            result.Constant = ic.IsOpaque ? ConstValue.Opaque(element) : ConstEvaluator.Select(composite, (int)ic.Int, element);
        }

        return result;
    }

    // ---- operators ---------------------------------------------------------------------------------------------------------

    private IrExpr? CheckUnary(UnaryExpr unary, Scope? scope)
    {
        switch (unary.Op)
        {
            case TokenKind.Amp:
                {
                    var reference = CheckRaw(unary.Operand, scope);
                    if (reference is null)
                    {
                        return null;
                    }

                    if (reference.Type is not ReferenceType rt)
                    {
                        Err(Diagnostics.InvalidOperandTypes, unary.Span, "The operand of '&' must name memory (a variable or part of one).");
                        return null;
                    }

                    if (rt.Space == AddressSpace.Handle || reference is IrSwizzle)
                    {
                        Err(Diagnostics.InvalidOperandTypes, unary.Span, "The address of a texture, sampler or vector component cannot be taken.");
                        return null;
                    }

                    return new IrAddressOf(reference) { Type = Types.Ptr(rt.Space, rt.Store, rt.Access), Span = unary.Span };
                }

            case TokenKind.Star:
                {
                    var pointer = CheckValue(unary.Operand, scope);
                    if (pointer is null)
                    {
                        return null;
                    }

                    if (pointer.Type is not PointerType pt)
                    {
                        Err(Diagnostics.InvalidOperandTypes, unary.Span, $"The operand of '*' must be a pointer, not '{pointer.Type}'.");
                        return null;
                    }

                    return new IrDeref(pointer) { Type = Types.Ref(pt.Space, pt.Store, pt.Access), Span = unary.Span };
                }
        }

        var operand = CheckValue(unary.Operand, scope);
        if (operand is null)
        {
            return null;
        }

        var element = Types.ElementOf(operand.Type);
        var valid = unary.Op switch
        {
            TokenKind.Minus => Types.IsNumericScalarOrVector(operand.Type) && element!.Kind != ScalarKind.U32,
            TokenKind.Bang => Types.IsBool(operand.Type),
            TokenKind.Tilde => Types.IsIntegerScalarOrVector(operand.Type),
            _ => false,
        };
        if (!valid)
        {
            Err(Diagnostics.InvalidOperandTypes, unary.Span, $"The operator '{OperatorText(unary.Op)}' cannot be applied to '{operand.Type}'.");
            return null;
        }

        var op = unary.Op switch { TokenKind.Minus => IrOperator.Negate, TokenKind.Bang => IrOperator.Not, _ => IrOperator.Complement };
        var result = new IrUnary(op, operand) { Type = operand.Type, Span = unary.Span, IsOverrideExpression = operand.IsOverrideExpression };
        if (operand.Constant is { } constant)
        {
            var value = _eval.Unary(unary.Op, constant, unary.Span);
            if (value is null)
            {
                return null;
            }

            result.Constant = value;
        }

        return result;
    }

    private IrExpr? CheckBinary(BinaryExpr binary, Scope? scope)
    {
        var left = CheckValue(binary.Left, scope);
        var mark = _diagnostics.Count;
        var right = CheckValue(binary.Right, scope);
        if (right is null && binary.Op is TokenKind.AmpAmp or TokenKind.PipePipe && left?.Constant is { IsOpaque: false, Scalar: bool decided }
            && decided == (binary.Op == TokenKind.PipePipe) && _diagnostics.DiscardConstantErrorsSince(mark))
        {
            // The right operand is never evaluated, so a constant-evaluation failure inside it is not an error; it still has to be a bool.
            right = new IrConstant { Type = ScalarType.Bool, Span = binary.Right.Span, Constant = ConstValue.Opaque(ScalarType.Bool), IsOverrideExpression = true };
        }

        if (left is null || right is null)
        {
            return null;
        }

        return MakeBinary(binary.Op, left, right, binary.Span);
    }

    private IrExpr? OperandError(TokenKind op, IrExpr left, IrExpr right, SourceSpan span)
    {
        Err(Diagnostics.InvalidOperandTypes, span, $"The operator '{OperatorText(op)}' cannot be applied to '{left.Type}' and '{right.Type}'.");
        return null;
    }

    private IrExpr? MakeBinary(TokenKind op, IrExpr left, IrExpr right, SourceSpan span)
    {
        var lt = left.Type;
        var rt = right.Type;
        IrType resultType;
        IrType leftTarget;
        IrType rightTarget;

        if (op is TokenKind.AmpAmp or TokenKind.PipePipe)
        {
            if (lt is not ScalarType { Kind: ScalarKind.Bool } || rt is not ScalarType { Kind: ScalarKind.Bool })
            {
                return OperandError(op, left, right, span);
            }

            resultType = ScalarType.Bool;
            leftTarget = rightTarget = ScalarType.Bool;
        }
        else if (op is TokenKind.LtLt or TokenKind.GtGt)
        {
            if (!Types.IsIntegerScalarOrVector(lt) || !Types.IsIntegerScalarOrVector(rt) || Types.ShapeOf(lt) != Types.ShapeOf(rt) || Types.ElementOf(rt)!.Kind is ScalarKind.I32)
            {
                return OperandError(op, left, right, span);
            }

            resultType = lt;
            leftTarget = lt;
            rightTarget = WithElement(rt, ScalarType.U32);
        }
        else
        {
            var el = Types.ElementOf(lt);
            var er = Types.ElementOf(rt);
            if (el is null || er is null || lt is ArrayType || rt is ArrayType)
            {
                return OperandError(op, left, right, span);
            }

            var u = Unify(el, er);
            if (u is null)
            {
                return OperandError(op, left, right, span);
            }

            var sl = Types.ShapeOf(lt);
            var sr = Types.ShapeOf(rt);
            var leftMatrix = lt as MatrixType;
            var rightMatrix = rt as MatrixType;
            IrType? result = null;
            switch (op)
            {
                case TokenKind.EqEq:
                case TokenKind.BangEq:
                case TokenKind.Lt:
                case TokenKind.LtEq:
                case TokenKind.Gt:
                case TokenKind.GtEq:
                    if (sl < 0 || sl != sr || (op is not (TokenKind.EqEq or TokenKind.BangEq) && u.Kind == ScalarKind.Bool))
                    {
                        return OperandError(op, left, right, span);
                    }

                    result = Types.Shaped(ScalarType.Bool, sl);
                    break;
                case TokenKind.Amp:
                case TokenKind.Pipe:
                case TokenKind.Caret:
                    if (sl < 0 || sl != sr || !(u.IsInteger || (u.Kind == ScalarKind.Bool && op != TokenKind.Caret)))
                    {
                        return OperandError(op, left, right, span);
                    }

                    result = Types.Shaped(u, sl);
                    break;
                default:
                    if (!u.IsNumeric)
                    {
                        return OperandError(op, left, right, span);
                    }

                    if (leftMatrix is not null || rightMatrix is not null)
                    {
                        if (!u.IsFloat || op is TokenKind.Slash or TokenKind.Percent)
                        {
                            return OperandError(op, left, right, span);
                        }

                        if (op is TokenKind.Plus or TokenKind.Minus)
                        {
                            if (leftMatrix is not null && rightMatrix is not null && leftMatrix.Columns == rightMatrix.Columns && leftMatrix.Rows == rightMatrix.Rows)
                            {
                                result = Types.Mat(leftMatrix.Columns, leftMatrix.Rows, u);
                            }
                        }
                        else if (leftMatrix is not null && rightMatrix is not null)
                        {
                            if (leftMatrix.Columns == rightMatrix.Rows)
                            {
                                result = Types.Mat(rightMatrix.Columns, leftMatrix.Rows, u);
                            }
                        }
                        else if (leftMatrix is not null && sr > 0)
                        {
                            if (leftMatrix.Columns == sr)
                            {
                                result = Types.Vec(leftMatrix.Rows, u);
                            }
                        }
                        else if (rightMatrix is not null && sl > 0)
                        {
                            if (sl == rightMatrix.Rows)
                            {
                                result = Types.Vec(rightMatrix.Columns, u);
                            }
                        }
                        else if (leftMatrix is not null && sr == 0)
                        {
                            result = WithElement(leftMatrix, u);
                        }
                        else if (rightMatrix is not null && sl == 0)
                        {
                            result = WithElement(rightMatrix, u);
                        }

                        if (result is null)
                        {
                            return OperandError(op, left, right, span);
                        }

                        break;
                    }

                    if (sl == sr)
                    {
                        result = Types.Shaped(u, sl);
                    }
                    else if (sl == 0)
                    {
                        result = Types.Vec(sr, u);
                    }
                    else if (sr == 0)
                    {
                        result = Types.Vec(sl, u);
                    }
                    else
                    {
                        return OperandError(op, left, right, span);
                    }

                    break;
            }

            resultType = result;
            leftTarget = WithElement(lt, u);
            rightTarget = WithElement(rt, u);
        }

        var l = ConvertTo(left, leftTarget, left.Span, "operand");
        var r = ConvertTo(right, rightTarget, right.Span, "operand");
        if (l is null || r is null)
        {
            return null;
        }

        var node = new IrBinary(ToIrOperator(op), l, r) { Type = resultType, Span = span, IsOverrideExpression = l.IsOverrideExpression && r.IsOverrideExpression };
        if (l.Constant is { } lc && r.Constant is { } rc)
        {
            var value = _eval.Binary(op, lc, rc, resultType, span);
            if (value is null)
            {
                return null;
            }

            node.Constant = value;
        }

        return node;
    }
}

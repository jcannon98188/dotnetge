using System.Collections.Generic;

namespace DotNetGE.Shaders.Compiler;

/// <summary>The pipeline stage of an entry point.</summary>
public enum ShaderStage
{
    /// <summary>A vertex shader.</summary>
    Vertex,

    /// <summary>A fragment shader.</summary>
    Fragment,

    /// <summary>A compute shader.</summary>
    Compute,
}

/// <summary>How a variable came to be.</summary>
public enum VariableKind
{
    /// <summary>A module-scope <c>var</c>.</summary>
    GlobalVar,

    /// <summary>A function-scope <c>var</c>.</summary>
    LocalVar,

    /// <summary>A function parameter.</summary>
    Parameter,

    /// <summary>A <c>const</c> declaration.</summary>
    Const,

    /// <summary>An <c>override</c> declaration.</summary>
    Override,

    /// <summary>A <c>let</c> declaration.</summary>
    Let,
}

/// <summary>A named value: a variable, constant, override, let or parameter.</summary>
public sealed class IrVariable
{
    internal IrVariable(string name, IrType type, VariableKind kind, SourceSpan span)
    {
        Name = name;
        Type = type;
        Kind = kind;
        Span = span;
    }

    /// <summary>The declared name.</summary>
    public string Name { get; }

    /// <summary>The value type (for a <c>var</c>, the type of the memory it names).</summary>
    public IrType Type { get; }

    /// <summary>The kind of declaration.</summary>
    public VariableKind Kind { get; }

    /// <summary>The declaration site.</summary>
    public SourceSpan Span { get; }

    /// <summary>The address space of a <c>var</c>.</summary>
    public AddressSpace Space { get; internal set; }

    /// <summary>The access mode of a <c>var</c>.</summary>
    public AccessMode Access { get; internal set; }

    /// <summary>The resource group, or <c>null</c>.</summary>
    public int? Group { get; internal set; }

    /// <summary>The resource binding, or <c>null</c>.</summary>
    public int? Binding { get; internal set; }

    /// <summary>The pipeline-overridable constant id of an override, or <c>null</c>.</summary>
    public int? OverrideId { get; internal set; }

    /// <summary>The initial value expression, if any.</summary>
    public IrExpr? Initializer { get; internal set; }

    /// <summary>The value of a constant.</summary>
    public ConstValue? Value { get; internal set; }

    internal IrFunction? Owner { get; set; }
}

// ---- expressions -----------------------------------------------------------------------------------------------------------

/// <summary>A typed expression.</summary>
public abstract class IrExpr
{
    /// <summary>The type of the expression; a <see cref="ReferenceType"/> when it names memory.</summary>
    public IrType Type { get; internal init; } = VoidType.Instance;

    /// <summary>The source range.</summary>
    public SourceSpan Span { get; internal init; }

    /// <summary>The value when the expression is a constant expression.</summary>
    public ConstValue? Constant { get; internal set; }

    /// <summary>True for constant expressions and for expressions built from constants and overrides only.</summary>
    public bool IsOverrideExpression { get; internal set; }
}

/// <summary>A constant value.</summary>
public sealed class IrConstant : IrExpr
{
}

/// <summary>A use of a variable, constant, override, let or parameter.</summary>
public sealed class IrVariableRef : IrExpr
{
    internal IrVariableRef(IrVariable variable)
    {
        Variable = variable;
    }

    /// <summary>The variable.</summary>
    public IrVariable Variable { get; }
}

/// <summary>A call to a user function.</summary>
public sealed class IrCall : IrExpr
{
    internal IrCall(IrFunction function, IReadOnlyList<IrExpr> arguments)
    {
        Function = function;
        Arguments = arguments;
    }

    /// <summary>The callee.</summary>
    public IrFunction Function { get; }

    /// <summary>The converted arguments.</summary>
    public IReadOnlyList<IrExpr> Arguments { get; }
}

/// <summary>A call to a builtin function.</summary>
public sealed class IrBuiltinCall : IrExpr
{
    internal IrBuiltinCall(string name, IReadOnlyList<IrExpr> arguments)
    {
        Name = name;
        Arguments = arguments;
    }

    /// <summary>The builtin name.</summary>
    public string Name { get; }

    /// <summary>The converted arguments.</summary>
    public IReadOnlyList<IrExpr> Arguments { get; }
}

/// <summary>A value constructor, <c>vec3&lt;f32&gt;(...)</c>, <c>S(...)</c>, <c>array(...)</c> (zero arguments gives the zero value).</summary>
public sealed class IrConstruct : IrExpr
{
    internal IrConstruct(IReadOnlyList<IrExpr> arguments)
    {
        Arguments = arguments;
    }

    /// <summary>The arguments.</summary>
    public IReadOnlyList<IrExpr> Arguments { get; }
}

/// <summary>A value conversion, <c>f32(x)</c>.</summary>
public sealed class IrConversion : IrExpr
{
    internal IrConversion(IrExpr operand)
    {
        Operand = operand;
    }

    /// <summary>The converted value.</summary>
    public IrExpr Operand { get; }
}

/// <summary>A reinterpretation of bits, <c>bitcast&lt;T&gt;(x)</c>.</summary>
public sealed class IrBitcast : IrExpr
{
    internal IrBitcast(IrExpr operand)
    {
        Operand = operand;
    }

    /// <summary>The reinterpreted value.</summary>
    public IrExpr Operand { get; }
}

/// <summary>The operators of the IR.</summary>
public enum IrOperator
{
    /// <summary>Unary minus.</summary>
    Negate,

    /// <summary>Logical not.</summary>
    Not,

    /// <summary>Bitwise complement.</summary>
    Complement,

    /// <summary>+</summary>
    Add,

    /// <summary>-</summary>
    Subtract,

    /// <summary>*</summary>
    Multiply,

    /// <summary>/</summary>
    Divide,

    /// <summary>%</summary>
    Remainder,

    /// <summary>&amp;</summary>
    And,

    /// <summary>|</summary>
    Or,

    /// <summary>^</summary>
    Xor,

    /// <summary>&lt;&lt;</summary>
    ShiftLeft,

    /// <summary>&gt;&gt;</summary>
    ShiftRight,

    /// <summary>==</summary>
    Equal,

    /// <summary>!=</summary>
    NotEqual,

    /// <summary>&lt;</summary>
    Less,

    /// <summary>&lt;=</summary>
    LessEqual,

    /// <summary>&gt;</summary>
    Greater,

    /// <summary>&gt;=</summary>
    GreaterEqual,

    /// <summary>&amp;&amp; (short-circuit)</summary>
    LogicalAnd,

    /// <summary>|| (short-circuit)</summary>
    LogicalOr,
}

/// <summary>A unary operation.</summary>
public sealed class IrUnary : IrExpr
{
    internal IrUnary(IrOperator op, IrExpr operand)
    {
        Operator = op;
        Operand = operand;
    }

    /// <summary>The operator.</summary>
    public IrOperator Operator { get; }

    /// <summary>The operand.</summary>
    public IrExpr Operand { get; }
}

/// <summary>A binary operation.</summary>
public sealed class IrBinary : IrExpr
{
    internal IrBinary(IrOperator op, IrExpr left, IrExpr right)
    {
        Operator = op;
        Left = left;
        Right = right;
    }

    /// <summary>The operator.</summary>
    public IrOperator Operator { get; }

    /// <summary>The left operand.</summary>
    public IrExpr Left { get; }

    /// <summary>The right operand.</summary>
    public IrExpr Right { get; }
}

/// <summary>Indexing a vector, matrix, array or pointer to one.</summary>
public sealed class IrIndex : IrExpr
{
    internal IrIndex(IrExpr target, IrExpr index)
    {
        Target = target;
        Index = index;
    }

    /// <summary>The indexed value or reference.</summary>
    public IrExpr Target { get; }

    /// <summary>The index.</summary>
    public IrExpr Index { get; }
}

/// <summary>Selecting a structure member.</summary>
public sealed class IrMember : IrExpr
{
    internal IrMember(IrExpr target, StructMember member)
    {
        Target = target;
        Member = member;
    }

    /// <summary>The structure value or reference.</summary>
    public IrExpr Target { get; }

    /// <summary>The member.</summary>
    public StructMember Member { get; }
}

/// <summary>A vector swizzle; one component selects a scalar.</summary>
public sealed class IrSwizzle : IrExpr
{
    internal IrSwizzle(IrExpr target, IReadOnlyList<int> components)
    {
        Target = target;
        Components = components;
    }

    /// <summary>The vector value or reference.</summary>
    public IrExpr Target { get; }

    /// <summary>The selected component indices.</summary>
    public IReadOnlyList<int> Components { get; }
}

/// <summary>Reading a value out of a reference.</summary>
public sealed class IrLoad : IrExpr
{
    internal IrLoad(IrExpr reference)
    {
        Reference = reference;
    }

    /// <summary>The reference that is read.</summary>
    public IrExpr Reference { get; }
}

/// <summary>Taking the address of a reference, <c>&amp;v</c>.</summary>
public sealed class IrAddressOf : IrExpr
{
    internal IrAddressOf(IrExpr reference)
    {
        Reference = reference;
    }

    /// <summary>The reference.</summary>
    public IrExpr Reference { get; }
}

/// <summary>Following a pointer, <c>*p</c>.</summary>
public sealed class IrDeref : IrExpr
{
    internal IrDeref(IrExpr pointer)
    {
        Pointer = pointer;
    }

    /// <summary>The pointer.</summary>
    public IrExpr Pointer { get; }
}

// ---- statements ------------------------------------------------------------------------------------------------------------

/// <summary>A statement of the structured IR.</summary>
public abstract class IrStatement
{
    /// <summary>The source range.</summary>
    public SourceSpan Span { get; internal init; }
}

/// <summary>A sequence of statements with its own scope.</summary>
public sealed class IrBlock : IrStatement
{
    /// <summary>The statements.</summary>
    public List<IrStatement> Statements { get; } = [];
}

/// <summary>A local declaration.</summary>
public sealed class IrDeclare : IrStatement
{
    internal IrDeclare(IrVariable variable, IrExpr? initializer)
    {
        Variable = variable;
        Initializer = initializer;
    }

    /// <summary>The declared variable.</summary>
    public IrVariable Variable { get; }

    /// <summary>The initial value.</summary>
    public IrExpr? Initializer { get; }
}

/// <summary>An assignment; compound assignments, increments and decrements are lowered to this.</summary>
public sealed class IrAssign : IrStatement
{
    internal IrAssign(IrExpr target, IrExpr value)
    {
        Target = target;
        Value = value;
    }

    /// <summary>The reference written to.</summary>
    public IrExpr Target { get; }

    /// <summary>The value stored.</summary>
    public IrExpr Value { get; }
}

/// <summary>A value computed and discarded: <c>_ = e;</c> or a call statement.</summary>
public sealed class IrEvaluate : IrStatement
{
    internal IrEvaluate(IrExpr expression)
    {
        Expression = expression;
    }

    /// <summary>The expression evaluated for its effects.</summary>
    public IrExpr Expression { get; }
}

/// <summary>An <c>if</c> statement.</summary>
public sealed class IrIf : IrStatement
{
    internal IrIf(IrExpr condition, IrBlock then, IrStatement? otherwise)
    {
        Condition = condition;
        Then = then;
        Else = otherwise;
    }

    /// <summary>The condition.</summary>
    public IrExpr Condition { get; }

    /// <summary>The block run when true.</summary>
    public IrBlock Then { get; }

    /// <summary>The block or nested <c>if</c> run when false.</summary>
    public IrStatement? Else { get; }
}

/// <summary>One clause of a <c>switch</c>.</summary>
public sealed class IrCase
{
    internal IrCase(IReadOnlyList<ConstValue?> selectors, IrBlock body)
    {
        Selectors = selectors;
        Body = body;
    }

    /// <summary>The selector values; <c>null</c> stands for <c>default</c>.</summary>
    public IReadOnlyList<ConstValue?> Selectors { get; }

    /// <summary>The body.</summary>
    public IrBlock Body { get; }
}

/// <summary>A <c>switch</c> statement.</summary>
public sealed class IrSwitch : IrStatement
{
    internal IrSwitch(IrExpr selector, IReadOnlyList<IrCase> cases)
    {
        Selector = selector;
        Cases = cases;
    }

    /// <summary>The selector expression.</summary>
    public IrExpr Selector { get; }

    /// <summary>The clauses.</summary>
    public IReadOnlyList<IrCase> Cases { get; }
}

/// <summary>A loop; <c>for</c> and <c>while</c> are lowered to this.</summary>
public sealed class IrLoop : IrStatement
{
    internal IrLoop(IrBlock body, IrBlock? continuing)
    {
        Body = body;
        Continuing = continuing;
    }

    /// <summary>The body.</summary>
    public IrBlock Body { get; }

    /// <summary>The continuing block.</summary>
    public IrBlock? Continuing { get; }
}

/// <summary>Leaves the innermost loop or switch.</summary>
public sealed class IrBreak : IrStatement
{
}

/// <summary>Leaves the loop when the condition holds; the last statement of a continuing block.</summary>
public sealed class IrBreakIf : IrStatement
{
    internal IrBreakIf(IrExpr condition)
    {
        Condition = condition;
    }

    /// <summary>The condition.</summary>
    public IrExpr Condition { get; }
}

/// <summary>Jumps to the continuing block of the innermost loop.</summary>
public sealed class IrContinue : IrStatement
{
}

/// <summary>Returns from the function.</summary>
public sealed class IrReturn : IrStatement
{
    internal IrReturn(IrExpr? value)
    {
        Value = value;
    }

    /// <summary>The returned value.</summary>
    public IrExpr? Value { get; }
}

/// <summary>Terminates the fragment invocation.</summary>
public sealed class IrDiscard : IrStatement
{
}

// ---- module ----------------------------------------------------------------------------------------------------------------

/// <summary>A function.</summary>
public sealed class IrFunction
{
    internal IrFunction(string name, SourceSpan span)
    {
        Name = name;
        Span = span;
    }

    /// <summary>The name.</summary>
    public string Name { get; }

    /// <summary>The declaration site.</summary>
    public SourceSpan Span { get; }

    /// <summary>The parameters.</summary>
    public List<IrVariable> Parameters { get; } = [];

    /// <summary>The return type; <see cref="VoidType"/> for none.</summary>
    public IrType ReturnType { get; internal set; } = VoidType.Instance;

    /// <summary>The body.</summary>
    public IrBlock Body { get; internal set; } = new();

    /// <summary>The stage when the function is an entry point.</summary>
    public ShaderStage? Stage { get; internal set; }

    internal FunctionDecl? Declaration { get; set; }

    internal HashSet<IrFunction> Callees { get; } = [];

    internal HashSet<IrVariable> GlobalsUsed { get; } = [];

    internal bool UsesDiscard { get; set; }

    internal string? FragmentOnlyBuiltin { get; set; }

    internal string? SubgroupBuiltin { get; set; }

    internal string? ComputeOnlyBuiltin { get; set; }
}

/// <summary>A user input or output of an entry point.</summary>
public sealed class IrIoVariable
{
    internal IrIoVariable(string name, IrType type)
    {
        Name = name;
        Type = type;
    }

    /// <summary>The parameter or member name.</summary>
    public string Name { get; }

    /// <summary>The type.</summary>
    public IrType Type { get; }

    /// <summary>The <c>@location</c>, or <c>null</c>.</summary>
    public int? Location { get; internal set; }

    /// <summary>The <c>@builtin</c> value name, or <c>null</c>.</summary>
    public string? Builtin { get; internal set; }

    /// <summary>The <c>@interpolate</c> type and sampling, or <c>null</c>.</summary>
    public string? Interpolation { get; internal set; }

    /// <summary>The <c>@blend_src</c> index (0 or 1) of a dual-source output, or <c>null</c>.</summary>
    public int? BlendSrc { get; internal set; }

    /// <summary>True when the value carries <c>@invariant</c> (only the position built-in may).</summary>
    public bool Invariant { get; internal set; }
}

/// <summary>An entry point of the module.</summary>
public sealed class IrEntryPoint
{
    internal IrEntryPoint(IrFunction function, ShaderStage stage, int[]? workgroupSize)
    {
        Function = function;
        Stage = stage;
        WorkgroupSize = workgroupSize;
    }

    /// <summary>The function.</summary>
    public IrFunction Function { get; }

    /// <summary>The function name.</summary>
    public string Name => Function.Name;

    /// <summary>The stage.</summary>
    public ShaderStage Stage { get; }

    /// <summary>The workgroup size (x, y, z) of a compute entry point, with 0 for a dimension given by an override; <c>null</c> otherwise.</summary>
    public int[]? WorkgroupSize { get; }

    /// <summary>The inputs, with structure parameters flattened to their members.</summary>
    public List<IrIoVariable> Inputs { get; } = [];

    /// <summary>The outputs, with a structure result flattened to its members.</summary>
    public List<IrIoVariable> Outputs { get; } = [];

    /// <summary>The resources (uniform buffers, storage buffers, textures, samplers) the entry point uses, statically.</summary>
    public List<IrVariable> Resources { get; } = [];
}

/// <summary>The typed IR of an accepted module.</summary>
public sealed class IrModule
{
    internal IrModule()
    {
    }

    /// <summary>The structure types.</summary>
    public List<StructType> Structs { get; } = [];

    /// <summary>The module-scope variables, constants and overrides in declaration order.</summary>
    public List<IrVariable> Globals { get; } = [];

    /// <summary>The functions, entry points included, in declaration order.</summary>
    public List<IrFunction> Functions { get; } = [];

    /// <summary>The entry points in declaration order.</summary>
    public List<IrEntryPoint> EntryPoints { get; } = [];

    /// <summary>The extensions enabled by <c>enable</c> directives.</summary>
    public List<string> Extensions { get; } = [];
}

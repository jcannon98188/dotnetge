using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DotNetGE.Shaders.Compiler;

/// <summary>How serious a diagnostic is. Only errors reject a Shader.</summary>
public enum DiagnosticSeverity
{
    /// <summary>The Shader is rejected.</summary>
    Error,

    /// <summary>The Shader is accepted; the construct deserves a look.</summary>
    Warning,
}

/// <summary>
/// One kind of diagnostic: a stable code (<c>WGSL1001</c>) and a stable name (<c>UnexpectedToken</c>) that never change once published,
/// plus the fix hint that goes with every report of it. Codes are never reused; a retired descriptor stays in the registry.
/// </summary>
public sealed class DiagnosticDescriptor
{
    internal DiagnosticDescriptor(string code, string name, DiagnosticSeverity severity, string fixHint)
    {
        Code = code;
        Name = name;
        Severity = severity;
        FixHint = fixHint;
    }

    /// <summary>The stable code, such as <c>WGSL1001</c>.</summary>
    public string Code { get; }

    /// <summary>The stable name, such as <c>UnexpectedCharacter</c>.</summary>
    public string Name { get; }

    /// <summary>Whether a report of this kind rejects the Shader.</summary>
    public DiagnosticSeverity Severity { get; }

    /// <summary>What to change to make the Shader valid.</summary>
    public string FixHint { get; }
}

/// <summary>A reported problem: structured as code, location, message and fix hint, readable by people and agents alike (ADR 0009).</summary>
public sealed class ShaderDiagnostic
{
    internal ShaderDiagnostic(DiagnosticDescriptor descriptor, SourceSpan span, string message)
    {
        Descriptor = descriptor;
        Span = span;
        Message = message;
    }

    /// <summary>The kind of diagnostic.</summary>
    public DiagnosticDescriptor Descriptor { get; }

    /// <summary>The stable code (<c>WGSL1001</c>).</summary>
    public string Code => Descriptor.Code;

    /// <summary>The stable name (<c>UnexpectedCharacter</c>).</summary>
    public string Name => Descriptor.Name;

    /// <summary>Whether this rejects the Shader.</summary>
    public DiagnosticSeverity Severity => Descriptor.Severity;

    /// <summary>Where in the source the problem is.</summary>
    public SourceSpan Span { get; }

    /// <summary>What is wrong, in terms of this Shader.</summary>
    public string Message { get; }

    /// <summary>What to change to fix it.</summary>
    public string FixHint => Descriptor.FixHint;

    /// <inheritdoc/>
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Span.Line}:{Span.Column}: {(Severity == DiagnosticSeverity.Error ? "error" : "warning")} {Code} {Name}: {Message} (hint: {FixHint})");
}

/// <summary>Collects the diagnostics of one compilation.</summary>
internal sealed class DiagnosticBag
{
    private readonly List<ShaderDiagnostic> _items = [];

    public IReadOnlyList<ShaderDiagnostic> Items => _items;

    public int ErrorCount { get; private set; }

    public bool HasErrors => ErrorCount > 0;

    /// <summary>The number of diagnostics reported so far.</summary>
    public int Count => _items.Count;

    /// <summary>
    /// Takes back the diagnostics reported since <paramref name="mark"/> when every one of them is a constant-evaluation error (the 3xxx group),
    /// which is what an operand that is never evaluated may produce without making the Shader invalid. Returns whether it did.
    /// </summary>
    public bool DiscardConstantErrorsSince(int mark)
    {
        if (_items.Count <= mark || _items.Skip(mark).Any(d => !d.Code.StartsWith("WGSL3", StringComparison.Ordinal)))
        {
            return false;
        }

        ErrorCount -= _items.Skip(mark).Count(d => d.Severity == DiagnosticSeverity.Error);
        _items.RemoveRange(mark, _items.Count - mark);
        return true;
    }

    public void Report(DiagnosticDescriptor descriptor, SourceSpan span, string message)
    {
        _items.Add(new ShaderDiagnostic(descriptor, span, message));
        if (descriptor.Severity == DiagnosticSeverity.Error)
        {
            ErrorCount++;
        }
    }
}

/// <summary>The registry of every diagnostic the compiler can report. Names and codes are stable; add new descriptors, never edit or reuse old ones.</summary>
public static class Diagnostics
{
    private static readonly List<DiagnosticDescriptor> s_all = [];

    /// <summary>Every descriptor, in code order.</summary>
    public static IReadOnlyList<DiagnosticDescriptor> All => s_all;

    private static DiagnosticDescriptor E(string code, string name, string hint)
    {
        var d = new DiagnosticDescriptor(code, name, DiagnosticSeverity.Error, hint);
        s_all.Add(d);
        return d;
    }

    // 1xxx: lexical and syntax
    internal static readonly DiagnosticDescriptor UnexpectedCharacter = E("WGSL1001", "UnexpectedCharacter", "Remove the character; WGSL source only contains the characters of the WGSL grammar.");
    internal static readonly DiagnosticDescriptor UnterminatedComment = E("WGSL1002", "UnterminatedComment", "Close the block comment with '*/'.");
    internal static readonly DiagnosticDescriptor InvalidNumericLiteral = E("WGSL1003", "InvalidNumericLiteral", "Write the literal in a form WGSL accepts, such as 12, 0x1F, 1.5, 1e3 or 2.0h.");
    internal static readonly DiagnosticDescriptor ExpectedToken = E("WGSL1004", "ExpectedToken", "Insert the missing token.");
    internal static readonly DiagnosticDescriptor ExpectedIdentifier = E("WGSL1005", "ExpectedIdentifier", "Write an identifier here.");
    internal static readonly DiagnosticDescriptor UnexpectedToken = E("WGSL1006", "UnexpectedToken", "Remove or replace the token; it does not fit the WGSL grammar here.");
    internal static readonly DiagnosticDescriptor ExpectedExpression = E("WGSL1007", "ExpectedExpression", "Write an expression here.");
    internal static readonly DiagnosticDescriptor ExpectedStatement = E("WGSL1008", "ExpectedStatement", "Write a statement here.");
    internal static readonly DiagnosticDescriptor ExpectedDeclaration = E("WGSL1009", "ExpectedDeclaration", "Only const, override, var, struct, alias, fn and const_assert declarations may appear at module scope.");
    internal static readonly DiagnosticDescriptor ExpectedType = E("WGSL1010", "ExpectedType", "Write a type here.");
    internal static readonly DiagnosticDescriptor ReservedWordUsed = E("WGSL1011", "ReservedWordUsed", "Pick another name; this word is a keyword or reserved by WGSL.");
    internal static readonly DiagnosticDescriptor InvalidIdentifier = E("WGSL1012", "InvalidIdentifier", "Identifiers may not start with two underscores or be a lone underscore.");
    internal static readonly DiagnosticDescriptor MixedBinaryOperators = E("WGSL1013", "MixedBinaryOperators", "Add parentheses; WGSL does not let these operators be chained without them.");
    internal static readonly DiagnosticDescriptor UnknownAttribute = E("WGSL1014", "UnknownAttribute", "Use one of the attributes WGSL defines.");
    internal static readonly DiagnosticDescriptor InvalidTemplateList = E("WGSL1015", "InvalidTemplateList", "Close the template list with '>' and list its arguments in the form the type or call expects.");
    internal static readonly DiagnosticDescriptor NestingTooDeep = E("WGSL1016", "NestingTooDeep", "Flatten the nesting; the compiler limits how deeply expressions and statements nest.");

    // 2xxx: names and types
    internal static readonly DiagnosticDescriptor UndefinedName = E("WGSL2001", "UndefinedName", "Declare the name before use at an enclosing scope, or fix its spelling.");
    internal static readonly DiagnosticDescriptor Redeclaration = E("WGSL2002", "Redeclaration", "Rename one of the declarations; a name can be declared once per scope.");
    internal static readonly DiagnosticDescriptor CyclicDeclaration = E("WGSL2003", "CyclicDeclaration", "Break the cycle; declarations and functions cannot depend on themselves, directly or indirectly.");
    internal static readonly DiagnosticDescriptor UnknownType = E("WGSL2004", "UnknownType", "Use a predeclared WGSL type or a structure or alias declared in this module.");
    internal static readonly DiagnosticDescriptor NotAType = E("WGSL2005", "NotAType", "Use a type here, not a variable, constant or function.");
    internal static readonly DiagnosticDescriptor NotAValue = E("WGSL2006", "NotAValue", "Use a value here, not a type or a function name.");
    internal static readonly DiagnosticDescriptor TypeMismatch = E("WGSL2007", "TypeMismatch", "Make the types agree; WGSL only converts abstract numeric values implicitly, so convert explicitly with a constructor such as f32(x).");
    internal static readonly DiagnosticDescriptor InvalidOperandTypes = E("WGSL2008", "InvalidOperandTypes", "Use operand types the operator supports, converting them explicitly if needed.");
    internal static readonly DiagnosticDescriptor InvalidConstructor = E("WGSL2009", "InvalidConstructor", "Pass the arguments the constructor accepts: nothing, a value to convert, or exactly the components of the type.");
    internal static readonly DiagnosticDescriptor InvalidSwizzle = E("WGSL2010", "InvalidSwizzle", "Use one to four letters from xyzw or from rgba (not mixed) that name existing components.");
    internal static readonly DiagnosticDescriptor UnknownMember = E("WGSL2011", "UnknownMember", "Use a member the structure declares.");
    internal static readonly DiagnosticDescriptor NotIndexable = E("WGSL2012", "NotIndexable", "Only vectors, matrices and arrays can be indexed.");
    internal static readonly DiagnosticDescriptor IndexOutOfBounds = E("WGSL2013", "IndexOutOfBounds", "Use a constant index inside the bounds of the vector, matrix or array.");
    internal static readonly DiagnosticDescriptor InvalidArraySize = E("WGSL2014", "InvalidArraySize", "Give the array a constant or override integer element count of at least 1.");
    internal static readonly DiagnosticDescriptor InvalidType = E("WGSL2015", "InvalidType", "Use a type that is allowed in this position.");
    internal static readonly DiagnosticDescriptor NotCallable = E("WGSL2016", "NotCallable", "Call a function, builtin or type constructor.");
    internal static readonly DiagnosticDescriptor NoMatchingOverload = E("WGSL2017", "NoMatchingOverload", "Pass arguments that match one of the builtin's signatures.");
    internal static readonly DiagnosticDescriptor WrongArgumentCount = E("WGSL2018", "WrongArgumentCount", "Pass exactly the arguments the function declares.");
    internal static readonly DiagnosticDescriptor InvalidStructure = E("WGSL2019", "InvalidStructure", "Declare the structure with members of plain types, with a runtime-sized array only as the last member.");

    // 3xxx: constant evaluation
    internal static readonly DiagnosticDescriptor ValueOutOfRange = E("WGSL3001", "ValueOutOfRange", "Use a value the type can represent.");
    internal static readonly DiagnosticDescriptor ConstantOverflow = E("WGSL3002", "ConstantOverflow", "Change the constant expression so its result is representable and defined.");
    internal static readonly DiagnosticDescriptor DivisionByZero = E("WGSL3003", "DivisionByZero", "Do not divide by a constant zero.");
    internal static readonly DiagnosticDescriptor ShiftOutOfRange = E("WGSL3004", "ShiftOutOfRange", "Shift by an amount from 0 up to the bit width minus one.");
    internal static readonly DiagnosticDescriptor NotConstant = E("WGSL3005", "NotConstant", "Use a constant expression here: literals, consts and constant builtins and operators over them.");
    internal static readonly DiagnosticDescriptor ConstAssertFailed = E("WGSL3006", "ConstAssertFailed", "Make the asserted condition true, or remove the const_assert.");

    // 4xxx: statements
    internal static readonly DiagnosticDescriptor InvalidAssignmentTarget = E("WGSL4001", "InvalidAssignmentTarget", "Assign to a variable or a part of one, not to a value.");
    internal static readonly DiagnosticDescriptor ReadOnlyTarget = E("WGSL4002", "ReadOnlyTarget", "Assign to memory that can be written, such as a var, a read_write storage buffer or a private variable.");
    internal static readonly DiagnosticDescriptor InvalidControlFlow = E("WGSL4003", "InvalidControlFlow", "Use break, continue, return and break-if only where WGSL allows them.");
    internal static readonly DiagnosticDescriptor MissingReturn = E("WGSL4004", "MissingReturn", "Return a value on every path through the function.");
    internal static readonly DiagnosticDescriptor DuplicateCase = E("WGSL4005", "DuplicateCase", "Use each case selector, and the default, only once in a switch.");
    internal static readonly DiagnosticDescriptor MissingDefault = E("WGSL4006", "MissingDefault", "Add a default clause to the switch.");
    internal static readonly DiagnosticDescriptor UnusedResult = E("WGSL4007", "UnusedResult", "Use the result, or discard it explicitly with '_ = ...;'.");

    // 5xxx: declarations, attributes and entry points
    internal static readonly DiagnosticDescriptor InvalidAttribute = E("WGSL5001", "InvalidAttribute", "Use the attribute only where, and with the arguments, WGSL allows it.");
    internal static readonly DiagnosticDescriptor InvalidAddressSpace = E("WGSL5002", "InvalidAddressSpace", "Use an address space that is allowed for this declaration.");
    internal static readonly DiagnosticDescriptor InvalidAccessMode = E("WGSL5003", "InvalidAccessMode", "Use an access mode that is allowed for this declaration.");
    internal static readonly DiagnosticDescriptor MissingBinding = E("WGSL5004", "MissingBinding", "Give the resource variable @group and @binding attributes.");
    internal static readonly DiagnosticDescriptor BindingConflict = E("WGSL5005", "BindingConflict", "Give each resource an entry point uses its own group and binding pair.");
    internal static readonly DiagnosticDescriptor InvalidEntryPoint = E("WGSL5006", "InvalidEntryPoint", "Declare the entry point as WGSL requires for its stage.");
    internal static readonly DiagnosticDescriptor InvalidBuiltinIO = E("WGSL5007", "InvalidBuiltinIO", "Use only the built-in values of the stage, with their types and directions.");
    internal static readonly DiagnosticDescriptor InvalidLocation = E("WGSL5008", "InvalidLocation", "Give every user-defined input and output a unique @location of a numeric scalar or vector type.");
    internal static readonly DiagnosticDescriptor InvalidInterpolation = E("WGSL5009", "InvalidInterpolation", "Use a valid @interpolate on user-defined stage outputs and inputs; integer values must be flat.");
    internal static readonly DiagnosticDescriptor InvalidLayout = E("WGSL5010", "InvalidLayout", "Change @size, @align or the member order so the type has a valid layout for its address space.");
    internal static readonly DiagnosticDescriptor UnknownExtension = E("WGSL5011", "UnknownExtension", "Name an extension or language feature that WGSL defines.");
    internal static readonly DiagnosticDescriptor ExtensionNotEnabled = E("WGSL5012", "ExtensionNotEnabled", "Add the matching 'enable' directive at the top of the module.");
    internal static readonly DiagnosticDescriptor DuplicateOverrideId = E("WGSL5013", "DuplicateOverrideId", "Give each override a distinct @id.");
    internal static readonly DiagnosticDescriptor StageMismatch = E("WGSL5014", "StageMismatch", "Call the function only from stages in which it is available.");

    // 6xxx: directives, Features and Variants (ADR 0009, ADR 0022)
    internal static readonly DiagnosticDescriptor UnknownDirective = E("WGSL6001", "UnknownDirective", "Use one of the directives import, require, optional, variant, if, else and endif.");
    internal static readonly DiagnosticDescriptor MalformedDirective = E("WGSL6002", "MalformedDirective", "Write the directive in the form its message shows.");
    internal static readonly DiagnosticDescriptor ImportNotFound = E("WGSL6003", "ImportNotFound", "Import a source the build knows by that name.");
    internal static readonly DiagnosticDescriptor ImportCycle = E("WGSL6004", "ImportCycle", "Break the cycle; a source cannot import itself, directly or through other imports.");
    internal static readonly DiagnosticDescriptor UnknownFeature = E("WGSL6005", "UnknownFeature", "Name one of the engine's Features; a WGSL extension that is no Feature, such as shader-f16, is not available.");
    internal static readonly DiagnosticDescriptor DuplicateToggle = E("WGSL6006", "DuplicateToggle", "Declare each toggle and each Feature once.");
    internal static readonly DiagnosticDescriptor UnbalancedConditional = E("WGSL6007", "UnbalancedConditional", "Close every '#if' with one '#endif' and use '#else' once inside an '#if'.");
    internal static readonly DiagnosticDescriptor UnknownToggle = E("WGSL6008", "UnknownToggle", "Declare the toggle with '#optional <feature> as <TOGGLE>' before testing or naming it.");
    internal static readonly DiagnosticDescriptor MissingFallbackVariant = E("WGSL6009", "MissingFallbackVariant", "List a Variant that needs none of the optional Features, last, so every device has a Variant that works.");
    internal static readonly DiagnosticDescriptor DuplicateVariant = E("WGSL6010", "DuplicateVariant", "Give each Variant its own name.");
    internal static readonly DiagnosticDescriptor FeatureNotAvailable = E("WGSL6011", "FeatureNotAvailable", "Require only Features a linked Backend can advertise, or make the Feature optional with '#optional'.");
    internal static readonly DiagnosticDescriptor FeatureNotDeclared = E("WGSL6012", "FeatureNotDeclared", "Declare the Feature with '#require' or '#optional' and remove the 'enable' line; the compiler writes it.");
    internal static readonly DiagnosticDescriptor ShadowedVariant = E("WGSL6013", "ShadowedVariant", "Move the Variant before the one that beats it, or remove it; the first Variant whose Features are all present wins, so this one can never be chosen.");
    internal static readonly DiagnosticDescriptor InconsistentVariantLayout = E("WGSL6014", "InconsistentVariantLayout", "Make the Variants agree on the type, group and binding of each resource and on the location and type of each vertex input.");
    internal static readonly DiagnosticDescriptor UnsupportedVertexInput = E("WGSL6015", "UnsupportedVertexInput", "Declare the vertex input as f32, vec2<f32>, vec3<f32>, vec4<f32> or u32; the RHI has no vertex format for other types.");

    // 7xxx: the SPIR-V backend (WGSL the compiler accepts but does not lower to SPIR-V in V1)
    internal static readonly DiagnosticDescriptor UnsupportedConstruct = E("WGSL7001", "UnsupportedConstruct", "Rewrite the code without the construct; the V1 SPIR-V backend does not lower it.");
    internal static readonly DiagnosticDescriptor UnsupportedType = E("WGSL7002", "UnsupportedType", "Use a type the V1 SPIR-V backend supports; f16 and its extension are not available because shader-f16 is no Feature.");
    internal static readonly DiagnosticDescriptor UnsupportedBuiltin = E("WGSL7003", "UnsupportedBuiltin", "Use another builtin function or built-in value; the V1 SPIR-V backend does not lower this one.");
    internal static readonly DiagnosticDescriptor MissingOverrideDefault = E("WGSL7004", "MissingOverrideDefault", "Give the override an initial value; V1 has no pipeline-overridable constants (ADR 0009), so every override is its default.");
}

using System;
using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>Rejections carry stable named diagnostics (ADR 0009): the registry of codes and names is a published surface that only ever grows.</summary>
public static class DiagnosticCases
{
    // The published codes and names. A change to this list is a breaking change to every tool that matches on a diagnostic: add new
    // descriptors at the end of their group, never rename or reuse one, and add the new entry here in the same change.
    private static readonly string[] s_published =
    [
        "WGSL1001:UnexpectedCharacter", "WGSL1002:UnterminatedComment", "WGSL1003:InvalidNumericLiteral", "WGSL1004:ExpectedToken", "WGSL1005:ExpectedIdentifier",
        "WGSL1006:UnexpectedToken", "WGSL1007:ExpectedExpression", "WGSL1008:ExpectedStatement", "WGSL1009:ExpectedDeclaration", "WGSL1010:ExpectedType",
        "WGSL1011:ReservedWordUsed", "WGSL1012:InvalidIdentifier", "WGSL1013:MixedBinaryOperators", "WGSL1014:UnknownAttribute", "WGSL1015:InvalidTemplateList",
        "WGSL1016:NestingTooDeep",
        "WGSL2001:UndefinedName", "WGSL2002:Redeclaration", "WGSL2003:CyclicDeclaration", "WGSL2004:UnknownType", "WGSL2005:NotAType", "WGSL2006:NotAValue",
        "WGSL2007:TypeMismatch", "WGSL2008:InvalidOperandTypes", "WGSL2009:InvalidConstructor", "WGSL2010:InvalidSwizzle", "WGSL2011:UnknownMember",
        "WGSL2012:NotIndexable", "WGSL2013:IndexOutOfBounds", "WGSL2014:InvalidArraySize", "WGSL2015:InvalidType", "WGSL2016:NotCallable",
        "WGSL2017:NoMatchingOverload", "WGSL2018:WrongArgumentCount", "WGSL2019:InvalidStructure",
        "WGSL3001:ValueOutOfRange", "WGSL3002:ConstantOverflow", "WGSL3003:DivisionByZero", "WGSL3004:ShiftOutOfRange", "WGSL3005:NotConstant",
        "WGSL3006:ConstAssertFailed",
        "WGSL4001:InvalidAssignmentTarget", "WGSL4002:ReadOnlyTarget", "WGSL4003:InvalidControlFlow", "WGSL4004:MissingReturn", "WGSL4005:DuplicateCase",
        "WGSL4006:MissingDefault", "WGSL4007:UnusedResult",
        "WGSL5001:InvalidAttribute", "WGSL5002:InvalidAddressSpace", "WGSL5003:InvalidAccessMode", "WGSL5004:MissingBinding", "WGSL5005:BindingConflict",
        "WGSL5006:InvalidEntryPoint", "WGSL5007:InvalidBuiltinIO", "WGSL5008:InvalidLocation", "WGSL5009:InvalidInterpolation", "WGSL5010:InvalidLayout",
        "WGSL5011:UnknownExtension", "WGSL5012:ExtensionNotEnabled", "WGSL5013:DuplicateOverrideId", "WGSL5014:StageMismatch",
        "WGSL6001:UnknownDirective", "WGSL6002:MalformedDirective", "WGSL6003:ImportNotFound", "WGSL6004:ImportCycle", "WGSL6005:UnknownFeature",
        "WGSL6006:DuplicateToggle", "WGSL6007:UnbalancedConditional", "WGSL6008:UnknownToggle", "WGSL6009:MissingFallbackVariant", "WGSL6010:DuplicateVariant",
        "WGSL6011:FeatureNotAvailable", "WGSL6012:FeatureNotDeclared", "WGSL6013:ShadowedVariant", "WGSL6014:InconsistentVariantLayout", "WGSL6015:UnsupportedVertexInput",
        "WGSL7001:UnsupportedConstruct", "WGSL7002:UnsupportedType", "WGSL7003:UnsupportedBuiltin", "WGSL7004:MissingOverrideDefault",
    ];

    [Case]
    public static void The_registry_keeps_every_published_code_and_name_unchanged()
    {
        var registry = Diagnostics.All.Select(d => d.Code + ":" + d.Name).ToArray();
        foreach (var published in s_published)
        {
            Assert.True(registry.Contains(published), "the published diagnostic " + published + " was renamed, recoded or removed");
        }
    }

    [Case]
    public static void Codes_and_names_are_unique_and_every_descriptor_has_a_fix_hint()
    {
        var all = Diagnostics.All;
        Assert.Equal(all.Count, all.Select(d => d.Code).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(all.Count, all.Select(d => d.Name).Distinct(StringComparer.Ordinal).Count());
        foreach (var d in all)
        {
            Assert.True(d.Code.Length == 8 && d.Code.StartsWith("WGSL", StringComparison.Ordinal) && d.Code.Skip(4).All(char.IsAsciiDigit), "malformed code " + d.Code);
            Assert.True(d.Name.Length > 0 && char.IsAsciiLetterUpper(d.Name[0]) && d.Name.All(char.IsAsciiLetterOrDigit), "malformed name " + d.Name);
            Assert.True(d.FixHint.Length > 0, d.Name + " has no fix hint");
        }
    }

    [Case]
    public static void A_rejection_reports_a_named_diagnostic_with_location_message_and_fix_hint()
    {
        var result = Wgsl.Compile("fn f() {\n  let x: i32 = 1.5;\n}\n");

        Assert.False(result.Succeeded);
        Assert.Null(result.Module);
        var diagnostic = result.Diagnostics.Single(d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal("TypeMismatch", diagnostic.Name);
        Assert.Equal("WGSL2007", diagnostic.Code);
        Assert.Equal(2, diagnostic.Span.Line);
        Assert.True(diagnostic.Span.Column > 1, "the span points into the line, at the initializer");
        Assert.True(diagnostic.Message.Contains("i32", StringComparison.Ordinal), "the message names the types involved: " + diagnostic.Message);
        Assert.True(diagnostic.FixHint.Length > 0);
    }

    [Case]
    public static void Syntax_errors_and_validation_errors_use_their_own_groups()
    {
        Assert.Equal("WGSL1", Wgsl.Compile("fn f( { }").Diagnostics.First().Code[..5]);
        Assert.Equal("WGSL2", Wgsl.Compile("fn f() { let a = b; }").Diagnostics.First().Code[..5]);
        Assert.Equal("WGSL3", Wgsl.Compile("const a = 1 / 0;").Diagnostics.First().Code[..5]);
        Assert.Equal("WGSL4", Wgsl.Compile("fn f() -> i32 { }").Diagnostics.First().Code[..5]);
        Assert.Equal("WGSL5", Wgsl.Compile("@compute fn f() {}").Diagnostics.First().Code[..5]);
    }
}

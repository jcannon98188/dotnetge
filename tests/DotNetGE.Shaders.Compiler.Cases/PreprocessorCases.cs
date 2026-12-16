using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>
/// The preprocessing layer of ADR 0009 and ADR 0022: <c>#import</c>, <c>#require</c>, <c>#optional</c>, the toggle <c>#if</c> and the Variant
/// list. The seam is <see cref="ShaderBuilder.Build(string, string, ShaderBuildOptions?)"/>: what comes out is the list of Variants, each with the
/// WGSL its toggles select and the Features it needs.
/// </summary>
public static class PreprocessorCases
{
    private const string Fragment = "@fragment fn fs() -> @location(0) vec4f { return vec4f(1.0); }\n";

    [Case]
    public static void A_Shader_without_directives_builds_one_Variant_that_needs_no_Feature()
    {
        var result = Shaders.Builds("Plain", Fragment);

        var variant = result.Variants.Single();
        Assert.Equal("Default", variant.Name);
        Assert.Equal(0, variant.Features.Count);
        Assert.Equal(0, result.RequiredFeatures.Count);
        Assert.Equal(0, result.OptionalFeatures.Count);
        Assert.Equal(Fragment, variant.Wgsl.TrimStart());
    }

    [Case]
    public static void An_import_splices_the_named_source_once_even_when_imported_twice()
    {
        var files = new Dictionary<string, string>
        {
            ["common/math.wgsl"] = "fn twice(x: f32) -> f32 { return x * 2.0; }\n",
            ["lighting.wgsl"] = "#import \"common/math.wgsl\"\nfn lit(x: f32) -> f32 { return twice(x); }\n",
        };

        var result = Shaders.Builds(
            "Imports",
            "#import \"lighting.wgsl\"\n#import \"common/math.wgsl\"\n@fragment fn fs() -> @location(0) vec4f { return vec4f(lit(1.0)); }\n",
            imports: files);

        var wgsl = result.Variants.Single().Wgsl;
        Assert.Equal(1, wgsl.Split("fn twice", StringSplitOptions.None).Length - 1);
        Assert.True(wgsl.Contains("fn lit", StringComparison.Ordinal));
    }

    [Case]
    public static void An_import_that_cannot_be_found_or_that_cycles_is_a_named_error()
    {
        Shaders.Fails("Missing", "#import \"nowhere.wgsl\"\n" + Fragment, "ImportNotFound");

        var files = new Dictionary<string, string>
        {
            ["a.wgsl"] = "#import \"b.wgsl\"\n",
            ["b.wgsl"] = "#import \"a.wgsl\"\n",
        };
        Shaders.Fails("Cycle", "#import \"a.wgsl\"\n" + Fragment, "ImportCycle", imports: files);
    }

    [Case]
    public static void A_diagnostic_in_an_imported_file_is_located_in_that_file()
    {
        var files = new Dictionary<string, string> { ["bad.wgsl"] = "\n\nfn broken() -> f32 { return true; }\n" };

        var result = Shaders.Fails("Located", "#import \"bad.wgsl\"\n" + Fragment, "TypeMismatch", imports: files);

        var diagnostic = result.Diagnostics.First(d => d.Name == "TypeMismatch");
        var (file, line) = result.Locate(diagnostic.Span);
        Assert.Equal("bad.wgsl", file);
        Assert.Equal(3, line);
    }

    [Case]
    public static void Require_joins_the_Shaders_required_Features_and_an_unknown_Feature_is_an_error()
    {
        var result = Shaders.Builds("Req", "#require timestamp-query\n#require clip-distances\n" + Fragment);

        Assert.SequenceEqual(new[] { "timestamp-query", "clip-distances" }, result.RequiredFeatures);
        Assert.SequenceEqual(new[] { "timestamp-query", "clip-distances" }, result.Variants.Single().Features);
        Shaders.Fails("Unknown", "#require not-a-feature\n" + Fragment, "UnknownFeature");
        Shaders.Fails("Wgsl", "#require shader-f16\n" + Fragment, "UnknownFeature");
    }

    private const string DualSource =
        "#optional dual-source-blending as DUAL_SOURCE\n" +
        "#variant Dual DUAL_SOURCE\n" +
        "#variant Plain\n" +
        "#if DUAL_SOURCE\n" +
        "struct Out { @location(0) @blend_src(0) color: vec4f, @location(0) @blend_src(1) mask: vec4f }\n" +
        "#else\n" +
        "struct Out { @location(0) color: vec4f }\n" +
        "#endif\n" +
        "@fragment fn fs() -> Out { var o: Out; return o; }\n";

    [Case]
    public static void A_toggle_selects_code_and_the_compiler_writes_the_enable_directive_only_in_the_Variant_that_uses_it()
    {
        var result = Shaders.Builds("Dual", DualSource);

        Assert.SequenceEqual(new[] { "Dual", "Plain" }, result.Variants.Select(v => v.Name));
        var dual = result.Variants[0];
        var plain = result.Variants[1];
        Assert.SequenceEqual(new[] { "dual-source-blending" }, dual.Features);
        Assert.Equal(0, plain.Features.Count);
        Assert.True(dual.Wgsl.Contains("enable dual_source_blending;", StringComparison.Ordinal), "the Dual Variant enables the extension");
        Assert.True(dual.Wgsl.Contains("@blend_src(1)", StringComparison.Ordinal));
        Assert.False(plain.Wgsl.Contains("enable", StringComparison.Ordinal), "the Plain Variant never mentions the extension");
        Assert.False(plain.Wgsl.Contains("@blend_src", StringComparison.Ordinal));
        Assert.SequenceEqual(new[] { "dual-source-blending" }, result.OptionalFeatures.Select(o => o.Feature));
        Assert.SequenceEqual(new[] { "DUAL_SOURCE" }, result.OptionalFeatures.Select(o => o.Toggle));
    }

    [Case]
    public static void Directives_never_move_a_line_so_a_diagnostic_points_at_the_authors_line()
    {
        const string source =
            "#optional dual-source-blending as DUAL_SOURCE\n" +
            "#variant Dual DUAL_SOURCE\n" +
            "#variant Plain\n" +
            "#if DUAL_SOURCE\n" +
            "fn unused() -> f32 { return 1.0; }\n" +
            "#endif\n" +
            "fn bad() -> f32 { return true; }\n" +
            Fragment;

        var result = Shaders.Fails("Lines", source, "TypeMismatch");

        Assert.Equal(7, result.Locate(result.Diagnostics.First(d => d.Name == "TypeMismatch").Span).Line);
    }

    [Case]
    public static void Conditionals_understand_not_and_or_and_nesting_and_report_unbalanced_ones()
    {
        const string head = "#optional clip-distances as CLIP\n#optional dual-source-blending as DUAL\n#variant Both CLIP DUAL\n#variant Clip CLIP\n#variant Plain\n";
        var result = Shaders.Builds(
            "Cond",
            head + "#if CLIP && DUAL\nconst a = 1;\n#else\n#if !CLIP || !DUAL\nconst a = 2;\n#endif\n#endif\n" + Fragment);

        Assert.True(result.Variants[0].Wgsl.Contains("const a = 1;", StringComparison.Ordinal));
        Assert.True(result.Variants[1].Wgsl.Contains("const a = 2;", StringComparison.Ordinal));
        Assert.False(result.Variants[1].Wgsl.Contains("const a = 1;", StringComparison.Ordinal));
        Shaders.Fails("Open", head + "#if CLIP\n" + Fragment, "UnbalancedConditional");
        Shaders.Fails("Close", head + "#endif\n" + Fragment, "UnbalancedConditional");
        Shaders.Fails("Else", head + "#else\n" + Fragment, "UnbalancedConditional");
        Shaders.Fails("Unknown", head + "#if NOPE\n#endif\n" + Fragment, "UnknownToggle");
    }

    [Case]
    public static void Malformed_and_unknown_directives_and_duplicate_toggles_are_named_errors()
    {
        Shaders.Fails("Unknown", "#pragma once\n" + Fragment, "UnknownDirective");
        Shaders.Fails("NoArg", "#require\n" + Fragment, "MalformedDirective");
        Shaders.Fails("NoAs", "#optional clip-distances CLIP\n" + Fragment, "MalformedDirective");
        Shaders.Fails("Dup", "#optional clip-distances as T\n#optional dual-source-blending as T\n#variant A T\n#variant B\n" + Fragment, "DuplicateToggle");
        Shaders.Fails("Same", "#optional clip-distances as A\n#optional clip-distances as B\n#variant X A B\n#variant Y\n" + Fragment, "DuplicateToggle");
    }

    [Case]
    public static void A_Shader_with_optional_Features_needs_a_Variant_that_needs_none_of_them()
    {
        Shaders.Fails("NoFallback", "#optional clip-distances as CLIP\n#variant Clip CLIP\n" + Fragment, "MissingFallbackVariant");
        Shaders.Fails("NoVariants", "#optional clip-distances as CLIP\n" + Fragment, "MissingFallbackVariant");
        Shaders.Builds("Fallback", "#optional clip-distances as CLIP\n#variant Clip CLIP\n#variant Plain\n" + Fragment);
    }

    [Case]
    public static void A_Variant_listed_after_one_it_can_never_beat_is_an_error_and_names_repeat_are_an_error()
    {
        const string head = "#optional clip-distances as CLIP\n#optional dual-source-blending as DUAL\n";
        Shaders.Fails("Shadowed", head + "#variant Clip CLIP\n#variant Both CLIP DUAL\n#variant Plain\n" + Fragment, "ShadowedVariant");
        Shaders.Fails("Dup", head + "#variant A CLIP\n#variant A\n" + Fragment, "DuplicateVariant");
        Shaders.Fails("Same", head + "#variant A CLIP\n#variant B CLIP\n#variant Plain\n" + Fragment, "ShadowedVariant");
        Shaders.Builds("Ordered", head + "#variant Both CLIP DUAL\n#variant Clip CLIP\n#variant Dual DUAL\n#variant Plain\n" + Fragment);
    }

    [Case]
    public static void A_Variant_names_only_toggles_the_Shader_declared()
    {
        Shaders.Fails("Undeclared", "#optional clip-distances as CLIP\n#variant A MISSING\n#variant Plain\n" + Fragment, "UnknownToggle");
    }

    [Case]
    public static void Using_an_extension_that_is_a_Feature_without_declaring_it_is_an_error()
    {
        Shaders.Fails(
            "Undeclared",
            "enable dual_source_blending;\nstruct Out { @location(0) @blend_src(0) a: vec4f, @location(0) @blend_src(1) b: vec4f }\n@fragment fn fs() -> Out { var o: Out; return o; }\n",
            "FeatureNotDeclared");
        Shaders.Builds(
            "Declared",
            "#require dual-source-blending\nstruct Out { @location(0) @blend_src(0) a: vec4f, @location(0) @blend_src(1) b: vec4f }\n@fragment fn fs() -> Out { var o: Out; return o; }\n");
    }

    [Case]
    public static void A_Feature_no_linked_Backend_can_advertise_fails_the_build_when_required_but_not_when_optional()
    {
        var offered = new[] { "timestamp-query" };
        Shaders.Fails("Missing", "#require clip-distances\n" + Fragment, "FeatureNotAvailable", backendFeatures: offered);
        Shaders.Builds("Present", "#require timestamp-query\n" + Fragment, backendFeatures: offered);
        Shaders.Builds("Optional", "#optional clip-distances as CLIP\n#variant Clip CLIP\n#variant Plain\n" + Fragment, backendFeatures: offered);
    }

    [Case]
    public static void The_Feature_names_the_compiler_accepts_are_the_RHI_Features()
    {
        Assert.SequenceEqual(DotNetGE.Rhi.FeatureNames.All.Select(DotNetGE.Rhi.FeatureNames.ToName), ShaderFeatures.Names);
    }
}

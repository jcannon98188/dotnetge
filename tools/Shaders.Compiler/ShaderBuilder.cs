using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace DotNetGE.Shaders.Compiler;

/// <summary>What the build knows beyond the Shader's own source.</summary>
public sealed class ShaderBuildOptions
{
    /// <summary>Resolves the name of an <c>#import</c> to its source text, or <c>null</c> when there is no such source.</summary>
    public Func<string, string?>? Imports { get; init; }

    /// <summary>
    /// The kebab-case Features the linked Backends can advertise (the union of their capabilities). A Shader that requires a Feature not in it fails
    /// to build; <c>null</c> skips the check (the generated <c>RequireFeature</c> attributes make the launcher's generator do it).
    /// </summary>
    public IReadOnlyCollection<string>? BackendFeatures { get; init; }

    /// <summary>True (the default) to emit a SPIR-V module for every Variant; false to stop at the typed IR.</summary>
    public bool EmitSpirv { get; init; } = true;

    /// <summary>The SPIR-V minor version of the emitted modules (3 to 5).</summary>
    public int SpirvMinorVersion { get; init; } = 3;
}

/// <summary>One compiled Variant of a Shader: the WGSL its toggles select, the Features it needs and its typed IR.</summary>
public sealed class ShaderVariant
{
    internal ShaderVariant(
        string name,
        IReadOnlyList<string> toggles,
        IReadOnlyList<string> features,
        IReadOnlyList<string> optionalFeatures,
        string wgsl,
        IrModule? module,
        SpirvResult? spirv = null)
    {
        Name = name;
        Toggles = toggles;
        Features = features;
        OptionalFeatures = optionalFeatures;
        Wgsl = wgsl;
        Module = module;
        Spirv = spirv;
    }

    /// <summary>The SPIR-V module of this Variant; <c>null</c> when it was not emitted.</summary>
    public SpirvResult? Spirv { get; }

    /// <summary>The Variant's name, such as <c>Dual</c>; <c>Default</c> for the one a Shader without <c>#variant</c> gets.</summary>
    public string Name { get; }

    /// <summary>The toggles this Variant turns on.</summary>
    public IReadOnlyList<string> Toggles { get; }

    /// <summary>Every Feature this Variant needs: the Shader's required ones, then the optional ones its toggles stand for.</summary>
    public IReadOnlyList<string> Features { get; }

    /// <summary>The Features only this Variant needs on top of the required ones; the selector tests these.</summary>
    public IReadOnlyList<string> OptionalFeatures { get; }

    /// <summary>The WGSL after preprocessing, with the <c>enable</c> directives the compiler wrote.</summary>
    public string Wgsl { get; }

    /// <summary>The typed IR; <c>null</c> when this Variant did not compile.</summary>
    public IrModule? Module { get; }
}

/// <summary>The outcome of building a Shader: its Variants, the Features it declares and every diagnostic.</summary>
public sealed class ShaderBuildResult
{
    private readonly IReadOnlyList<SourceLine> _lines;

    internal ShaderBuildResult(
        string name,
        IReadOnlyList<ShaderDiagnostic> diagnostics,
        IReadOnlyList<ShaderVariant> variants,
        IReadOnlyList<string> required,
        IReadOnlyList<OptionalFeature> optional,
        IReadOnlyList<SourceLine> lines,
        bool succeeded,
        ShaderReflection? reflection = null)
    {
        Reflection = reflection;
        Name = name;
        Diagnostics = diagnostics;
        Variants = variants;
        RequiredFeatures = required;
        OptionalFeatures = optional;
        _lines = lines;
        Succeeded = succeeded;
    }

    /// <summary>The Shader's name.</summary>
    public string Name { get; }

    /// <summary>True when every Variant compiled and the Shader's declarations are valid.</summary>
    public bool Succeeded { get; }

    /// <summary>Every diagnostic, deduplicated across Variants.</summary>
    public IReadOnlyList<ShaderDiagnostic> Diagnostics { get; }

    /// <summary>The Variants, most capable first (the order of the <c>#variant</c> lines).</summary>
    public IReadOnlyList<ShaderVariant> Variants { get; }

    /// <summary>The Features of <c>#require</c>, in declaration order.</summary>
    public IReadOnlyList<string> RequiredFeatures { get; }

    /// <summary>The Features of <c>#optional</c> with the toggle each defines.</summary>
    public IReadOnlyList<OptionalFeature> OptionalFeatures { get; }

    /// <summary>What the generator needs to know about the Shader; <c>null</c> when the build failed.</summary>
    public ShaderReflection? Reflection { get; }

    /// <summary>The source file (<c>&lt;shader&gt;</c> for the Shader itself, else the import name) and one-based line a diagnostic points at.</summary>
    public (string File, int Line) Locate(SourceSpan span)
    {
        var index = span.Line - 1;
        return index >= 0 && index < _lines.Count ? (_lines[index].File, _lines[index].FileLine) : ("<shader>", span.Line);
    }
}

/// <summary>
/// The Shader Compiler's build layer (ADR 0009, ADR 0022): runs the preprocessing layer, derives the Variant list, writes each Variant's
/// <c>enable</c> directives and compiles every Variant with the WGSL front-end.
/// </summary>
public static partial class ShaderBuilder
{
    private const string DefaultVariant = "Default";

    private static readonly Regex s_enable = new(@"\benable\s+([A-Za-z0-9_,\s]+?)\s*;", RegexOptions.CultureInvariant);

    /// <summary>Builds one Shader; <paramref name="name"/> is only a label for the result.</summary>
    public static ShaderBuildResult Build(string name, string source, ShaderBuildOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(source);
        var bag = new DiagnosticBag();
        var shader = Preprocessor.Read(source, options?.Imports, bag);

        IReadOnlyList<VariantDeclaration> declared = shader.Variants;
        if (declared.Count == 0 && shader.Optional.Count == 0)
        {
            declared = [new VariantDeclaration(DefaultVariant, [], new SourceSpan(0, 0, 1, 1))];
        }

        CheckVariantList(shader, declared, bag);
        CheckBackend(shader, options?.BackendFeatures, bag);

        var variants = new List<ShaderVariant>();
        var seen = new HashSet<(string, int, string)>();
        var diagnostics = new List<ShaderDiagnostic>(bag.Items);
        if (!bag.HasErrors)
        {
            foreach (var declaration in declared)
            {
                var variant = BuildVariant(shader, declaration, diagnostics, seen, options ?? new ShaderBuildOptions());
                variants.Add(variant);
            }
        }

        ShaderReflection? reflection = null;
        if (!diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error) && variants.Count > 0)
        {
            var found = new List<ShaderDiagnostic>();
            reflection = ShaderReflector.Reflect(name, shader.Required, shader.Optional, variants, found);
            foreach (var diagnostic in found)
            {
                Add(diagnostics, seen, diagnostic);
            }
        }

        var succeeded = !diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);
        return new ShaderBuildResult(name, diagnostics, succeeded ? variants : [], shader.Required, shader.Optional, shader.Lines, succeeded, succeeded ? reflection : null);
    }

    private static void CheckVariantList(PreprocessedShader shader, IReadOnlyList<VariantDeclaration> declared, DiagnosticBag bag)
    {
        if (shader.Optional.Count > 0 && !declared.Any(v => v.Toggles.Count == 0))
        {
            bag.Report(
                Diagnostics.MissingFallbackVariant,
                declared.Count > 0 ? declared[^1].Span : new SourceSpan(0, 0, 1, 1),
                "The Shader has optional Features but no Variant that needs none of them; add '#variant <Name>' with no toggles as the last Variant.");
        }

        for (var j = 1; j < declared.Count; j++)
        {
            for (var i = 0; i < j; i++)
            {
                if (declared[i].Toggles.All(t => declared[j].Toggles.Contains(t)))
                {
                    bag.Report(
                        Diagnostics.ShadowedVariant,
                        declared[j].Span,
                        "The Variant '" + declared[j].Name + "' can never be chosen: '" + declared[i].Name + "' is listed before it and needs no Feature the other does not.");
                    break;
                }
            }
        }
    }

    private static void CheckBackend(PreprocessedShader shader, IReadOnlyCollection<string>? backend, DiagnosticBag bag)
    {
        if (backend is null)
        {
            return;
        }

        foreach (var feature in shader.Required.Where(f => !backend.Contains(f, StringComparer.Ordinal)))
        {
            bag.Report(
                Diagnostics.FeatureNotAvailable,
                shader.FeatureSpans.TryGetValue(feature, out var span) ? span : new SourceSpan(0, 0, 1, 1),
                "No linked Backend can advertise the required Feature '" + feature + "'; the Backends offer " + (backend.Count == 0 ? "none" : string.Join(", ", backend)) + ".");
        }
    }

    private static ShaderVariant BuildVariant(
        PreprocessedShader shader,
        VariantDeclaration declaration,
        List<ShaderDiagnostic> diagnostics,
        HashSet<(string, int, string)> seen,
        ShaderBuildOptions options)
    {
        var on = new HashSet<string>(declaration.Toggles, StringComparer.Ordinal);
        var optional = shader.Optional.Where(o => on.Contains(o.Toggle)).Select(o => o.Feature).ToList();
        var features = shader.Required.Concat(optional).ToList();

        var written = WrittenExtensions(Preprocessor.Render(shader, on, []));
        var extensions = new List<string>();
        foreach (var feature in features)
        {
            if (ShaderFeatures.ExtensionOf(feature) is { } extension && !written.Contains(extension))
            {
                extensions.Add(extension);
            }
        }

        var wgsl = Preprocessor.Render(shader, on, extensions);
        var lines = Preprocessor.SplitLines(wgsl);
        foreach (var extension in written)
        {
            if (ShaderFeatures.FeatureOf(extension) is { } feature && !features.Contains(feature))
            {
                var line = Array.FindIndex(lines, l => s_enable.Matches(l).Any(m => m.Groups[1].Value.Split(',').Any(e => e.Trim() == extension)));
                var span = new SourceSpan(0, 0, line + 1, 1);
                Add(diagnostics, seen, new ShaderDiagnostic(
                    Diagnostics.FeatureNotDeclared,
                    span,
                    "'enable " + extension + ";' needs the Feature '" + feature + "'; declare it with '#require " + feature + "' or '#optional " + feature + " as <TOGGLE>'."));
            }
        }

        var compiled = WgslCompiler.Compile(wgsl);
        foreach (var diagnostic in compiled.Diagnostics)
        {
            Add(diagnostics, seen, diagnostic);
        }

        SpirvResult? spirv = null;
        if (options.EmitSpirv && compiled.Module is { } module && !compiled.Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            spirv = SpirvBackend.Emit(module, new SpirvOptions { MinorVersion = options.SpirvMinorVersion });
            foreach (var diagnostic in spirv.Diagnostics)
            {
                Add(diagnostics, seen, diagnostic);
            }
        }

        return new ShaderVariant(declaration.Name, declaration.Toggles, features, optional, wgsl, compiled.Module, spirv);
    }

    private static HashSet<string> WrittenExtensions(string wgsl)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in s_enable.Matches(wgsl))
        {
            foreach (var part in match.Groups[1].Value.Split(','))
            {
                names.Add(part.Trim());
            }
        }

        return names;
    }

    private static void Add(List<ShaderDiagnostic> diagnostics, HashSet<(string, int, string)> seen, ShaderDiagnostic diagnostic)
    {
        if (seen.Add((diagnostic.Code, diagnostic.Span.Line, diagnostic.Message)))
        {
            diagnostics.Add(diagnostic);
        }
    }
}

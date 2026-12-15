using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace DotNetGE.Launcher.Generators;

/// <summary>
/// The one generator that merges every Requirement a Launcher links (ADR 0022). It reads <c>[assembly: RequireFeature]</c> and
/// <c>[assembly: RequireLimit]</c> from the Launcher's own assembly and every assembly it references, adds the texture-compression Feature the
/// <c>TextureCompression</c> property asks for (ADR 0023), checks the required Features against every linked Backend's
/// <c>[assembly: BackendFeatures]</c> and emits the merged set as <c>DotNetGE.Launcher.GeneratedRequirements</c>: a <c>RequirementSet</c> for the
/// start-up check and the Boot Manifest JSON for the browser Worker Host. Limits cannot be build-checked; the start-up check owns them.
/// </summary>
/// <remarks>
/// The generator does not reference the Rhi: it matches the attributes by metadata name and reads enum values from the attribute's own enum type,
/// so one generator works with any Rhi it ships beside. Nothing is generated when the compilation does not reference the Rhi.
/// </remarks>
[Generator(LanguageNames.CSharp)]
public sealed class RequirementsGenerator : IIncrementalGenerator
{
    private const string RhiNamespace = "DotNetGE.Rhi";
    private const string TextureCompressionProperty = "build_property.TextureCompression";

    /// <summary>A required Feature a linked Backend does not publish.</summary>
    internal static readonly DiagnosticDescriptor MissingFeature = new(
        "DNGELG001",
        "A required Feature is not published by a linked Backend",
        "Required Feature '{0}' ({1}) is not published by Backend '{2}'; remove the Requirement, make it optional, or link a Backend that can advertise it",
        "DotNetGE.Launcher",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    /// <summary>A <c>TextureCompression</c> value that names no texture-compression Feature.</summary>
    internal static readonly DiagnosticDescriptor InvalidTextureCompression = new(
        "DNGELG002",
        "Unknown TextureCompression value",
        "TextureCompression '{0}' is not one of BC, ASTC, ETC2 or None",
        "DotNetGE.Launcher",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var textureCompression = context.AnalyzerConfigOptionsProvider.Select((provider, _) =>
            provider.GlobalOptions.TryGetValue(TextureCompressionProperty, out var value) ? value : null);

        var result = context.CompilationProvider
            .Combine(textureCompression)
            .Select((pair, _) => Analyze(pair.Left, pair.Right));

        context.RegisterSourceOutput(result, static (production, outcome) =>
        {
            foreach (var (descriptor, arguments) in outcome.Diagnostics)
            {
                production.ReportDiagnostic(Diagnostic.Create(descriptor, Location.None, [.. arguments]));
            }

            if (outcome.Source is not null)
            {
                production.AddSource("GeneratedRequirements.g.cs", SourceText.From(outcome.Source, Encoding.UTF8));
            }
        });
    }

    private static Outcome Analyze(Compilation compilation, string? textureCompression)
    {
        if (compilation.GetTypeByMetadataName(RhiNamespace + ".RequirementSet") is null)
        {
            return Outcome.Nothing;
        }

        var featureType = compilation.GetTypeByMetadataName(RhiNamespace + ".Feature");
        var diagnostics = new List<(DiagnosticDescriptor, string[])>();

        var required = new SortedDictionary<int, Named>();
        var optional = new SortedDictionary<int, Named>();
        var declaredBy = new Dictionary<int, SortedSet<string>>();
        var limits = new SortedDictionary<int, LimitValue>();

        var assemblies = new List<IAssemblySymbol> { compilation.Assembly };
        assemblies.AddRange(compilation.SourceModule.ReferencedAssemblySymbols);
        assemblies.Sort((a, b) => string.CompareOrdinal(a.Identity.Name, b.Identity.Name));

        foreach (var assembly in assemblies)
        {
            foreach (var attribute in assembly.GetAttributes())
            {
                switch (attribute.AttributeClass?.ToDisplayString())
                {
                    case RhiNamespace + ".RequireFeatureAttribute" when attribute.ConstructorArguments.Length == 1:
                        if (ReadFeature(attribute.ConstructorArguments[0]) is { } feature)
                        {
                            var isOptional = attribute.NamedArguments.Any(a => a.Key == "Optional" && a.Value.Value is true);
                            if (isOptional)
                            {
                                optional[feature.Value] = feature;
                            }
                            else
                            {
                                required[feature.Value] = feature;
                                Declare(declaredBy, feature.Value, $"assembly '{assembly.Identity.Name}'");
                            }
                        }

                        break;

                    case RhiNamespace + ".RequireLimitAttribute" when attribute.ConstructorArguments.Length == 2:
                        if (ReadLimit(attribute.ConstructorArguments[0], attribute.ConstructorArguments[1]) is { } limit)
                        {
                            limits[limit.Value] = limits.TryGetValue(limit.Value, out var existing) ? Merge(existing, limit) : limit;
                        }

                        break;
                }
            }
        }

        ApplyTextureCompression(textureCompression, featureType, required, declaredBy, diagnostics);

        foreach (var value in required.Keys)
        {
            optional.Remove(value);
        }

        foreach (var backend in assemblies.Where(a => !SymbolEqualityComparer.Default.Equals(a, compilation.Assembly)))
        {
            var published = Published(backend);
            if (published is null)
            {
                continue;
            }

            foreach (var feature in required.Values)
            {
                if (!published.Contains(feature.Value))
                {
                    diagnostics.Add((MissingFeature, [feature.Kebab, string.Join(", ", declaredBy[feature.Value]), backend.Identity.Name]));
                }
            }
        }

        return new Outcome(Emit(required.Values, optional.Values, limits.Values), [.. diagnostics.Select(d => (d.Item1, (IReadOnlyList<string>)d.Item2))]);
    }

    private static void ApplyTextureCompression(
        string? setting,
        INamedTypeSymbol? featureType,
        SortedDictionary<int, Named> required,
        Dictionary<int, SortedSet<string>> declaredBy,
        List<(DiagnosticDescriptor, string[])> diagnostics)
    {
        var value = string.IsNullOrWhiteSpace(setting) ? "BC" : setting!.Trim();
        string? member = value.ToUpperInvariant() switch
        {
            "BC" => "TextureCompressionBc",
            "ASTC" => "TextureCompressionAstc",
            "ETC2" => "TextureCompressionEtc2",
            "NONE" => null,
            _ => "",
        };

        if (member is null)
        {
            return;
        }

        if (member.Length == 0)
        {
            diagnostics.Add((InvalidTextureCompression, [value]));
            return;
        }

        if (featureType is not null && FindMember(featureType, member) is { } feature)
        {
            required[feature.Value] = feature;
            Declare(declaredBy, feature.Value, $"the TextureCompression={value} setting");
        }
    }

    private static void Declare(Dictionary<int, SortedSet<string>> declaredBy, int feature, string declarer)
    {
        if (!declaredBy.TryGetValue(feature, out var set))
        {
            declaredBy[feature] = set = new SortedSet<string>(StringComparer.Ordinal);
        }

        set.Add(declarer);
    }

    private static HashSet<int>? Published(IAssemblySymbol assembly)
    {
        HashSet<int>? published = null;
        foreach (var attribute in assembly.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() != RhiNamespace + ".BackendFeaturesAttribute")
            {
                continue;
            }

            published ??= [];
            if (attribute.ConstructorArguments.Length == 1 && attribute.ConstructorArguments[0].Kind == TypedConstantKind.Array)
            {
                foreach (var item in attribute.ConstructorArguments[0].Values)
                {
                    if (ReadFeature(item) is { } feature)
                    {
                        published.Add(feature.Value);
                    }
                }
            }
        }

        return published;
    }

    private static Named? ReadFeature(TypedConstant constant) => ReadEnum(constant) is { } member
        ? new Named(member.Value, member.Name, FeatureKebab(member.Name))
        : null;

    private static Named? FindMember(INamedTypeSymbol enumType, string name)
    {
        foreach (var field in enumType.GetMembers().OfType<IFieldSymbol>())
        {
            if (field.HasConstantValue && field.Name == name && field.ConstantValue is int value)
            {
                return new Named(value, name, FeatureKebab(name));
            }
        }

        return null;
    }

    private static LimitValue? ReadLimit(TypedConstant limit, TypedConstant value)
    {
        if (ReadEnum(limit) is not { } member || value.Value is not ulong amount)
        {
            return null;
        }

        var lowerIsBetter = member.Name is "MinUniformBufferOffsetAlignment" or "MinStorageBufferOffsetAlignment";
        return new LimitValue(member.Value, member.Name, char.ToLowerInvariant(member.Name[0]) + member.Name.Substring(1), amount, lowerIsBetter);
    }

    private static LimitValue Merge(LimitValue a, LimitValue b) =>
        new(a.Value, a.Member, a.CamelName, a.LowerIsBetter ? Math.Min(a.Amount, b.Amount) : Math.Max(a.Amount, b.Amount), a.LowerIsBetter);

    private static (int Value, string Name)? ReadEnum(TypedConstant constant)
    {
        if (constant.Kind != TypedConstantKind.Enum || constant.Type is not INamedTypeSymbol type || constant.Value is null)
        {
            return null;
        }

        var value = Convert.ToInt32(constant.Value, System.Globalization.CultureInfo.InvariantCulture);
        foreach (var field in type.GetMembers().OfType<IFieldSymbol>())
        {
            if (field.HasConstantValue && field.ConstantValue is int candidate && candidate == value)
            {
                return (value, field.Name);
            }
        }

        return null;
    }

    /// <summary>The kebab-case name of a Feature as it appears in diagnostics and the Boot Manifest. Mirrors <c>FeatureNames.ToName</c>; a test keeps them in step.</summary>
    private static string FeatureKebab(string member) => member switch
    {
        "Depth32FloatStencil8" => "depth32float-stencil8",
        "Rg11B10UfloatRenderable" => "rg11b10ufloat-renderable",
        _ => Kebab(member),
    };

    private static string Kebab(string pascal)
    {
        var builder = new StringBuilder(pascal.Length + 4);
        for (var i = 0; i < pascal.Length; i++)
        {
            var c = pascal[i];
            if (char.IsUpper(c))
            {
                if (i > 0)
                {
                    builder.Append('-');
                }

                builder.Append(char.ToLowerInvariant(c));
            }
            else
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    private static string Emit(IEnumerable<Named> required, IEnumerable<Named> optional, IEnumerable<LimitValue> limits)
    {
        var requiredList = required.ToList();
        var optionalList = optional.ToList();
        var limitList = limits.ToList();

        var manifest = new StringBuilder();
        manifest.Append("{\"requiredFeatures\":[").Append(string.Join(",", requiredList.Select(f => "\"" + f.Kebab + "\""))).Append("],");
        manifest.Append("\"optionalFeatures\":[").Append(string.Join(",", optionalList.Select(f => "\"" + f.Kebab + "\""))).Append("],");
        manifest.Append("\"minimumLimits\":{").Append(string.Join(",", limitList.Select(l => "\"" + l.CamelName + "\":" + l.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture)))).Append("}}");

        var source = new StringBuilder();
        source.Append("// <auto-generated/>\n");
        source.Append("// Generated by DotNetGE.Launcher.Generators (ADR 0022). Do not edit.\n");
        source.Append("#nullable enable\n\n");
        source.Append("namespace DotNetGE.Launcher\n{\n");
        source.Append("    /// <summary>The Requirements of this Launcher after merging every declaration it links (ADR 0022).</summary>\n");
        source.Append("    internal static class GeneratedRequirements\n    {\n");
        source.Append("        /// <summary>The merged Requirements, read by the start-up check.</summary>\n");
        source.Append("        public static global::DotNetGE.Rhi.RequirementSet Merged { get; } = new global::DotNetGE.Rhi.RequirementSet(\n");
        AppendFeatures(source, requiredList);
        source.Append(",\n");
        AppendFeatures(source, optionalList);
        source.Append(",\n");
        source.Append("            new global::System.Collections.Generic.KeyValuePair<global::DotNetGE.Rhi.Limit, ulong>[]\n            {\n");
        foreach (var limit in limitList)
        {
            source.Append("                new global::System.Collections.Generic.KeyValuePair<global::DotNetGE.Rhi.Limit, ulong>(global::DotNetGE.Rhi.Limit.")
                .Append(limit.Member).Append(", ").Append(limit.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append("UL),\n");
        }

        source.Append("            });\n\n");
        source.Append("        /// <summary>The Boot Manifest the browser Worker Host compares the adapter against before it requests a Device.</summary>\n");
        source.Append("        public const string BootManifestJson = \"").Append(manifest.ToString().Replace("\"", "\\\"")).Append("\";\n");
        source.Append("    }\n}\n");
        return source.ToString();
    }

    private static void AppendFeatures(StringBuilder source, List<Named> features)
    {
        source.Append("            new global::DotNetGE.Rhi.Feature[]\n            {\n");
        foreach (var feature in features)
        {
            source.Append("                global::DotNetGE.Rhi.Feature.").Append(feature.Member).Append(",\n");
        }

        source.Append("            }");
    }

    private sealed class Named(int value, string member, string kebab)
    {
        public int Value { get; } = value;

        public string Member { get; } = member;

        public string Kebab { get; } = kebab;
    }

    private sealed class LimitValue(int value, string member, string camelName, ulong amount, bool lowerIsBetter)
    {
        public int Value { get; } = value;

        public string Member { get; } = member;

        public string CamelName { get; } = camelName;

        public ulong Amount { get; } = amount;

        public bool LowerIsBetter { get; } = lowerIsBetter;
    }

    /// <summary>The generator's result, with value equality so an unchanged result does not re-run the output step.</summary>
    private sealed class Outcome : IEquatable<Outcome>
    {
        public static readonly Outcome Nothing = new(null, []);

        public Outcome(string? source, ImmutableArray<(DiagnosticDescriptor Descriptor, IReadOnlyList<string> Arguments)> diagnostics)
        {
            Source = source;
            Diagnostics = diagnostics;
        }

        public string? Source { get; }

        public ImmutableArray<(DiagnosticDescriptor Descriptor, IReadOnlyList<string> Arguments)> Diagnostics { get; }

        public bool Equals(Outcome? other) => other is not null
            && Source == other.Source
            && Diagnostics.Length == other.Diagnostics.Length
            && Diagnostics.Zip(other.Diagnostics, (a, b) => a.Descriptor.Id == b.Descriptor.Id && a.Arguments.SequenceEqual(b.Arguments)).All(same => same);

        public override bool Equals(object? obj) => Equals(obj as Outcome);

        public override int GetHashCode() => Source?.GetHashCode() ?? 0;
    }
}

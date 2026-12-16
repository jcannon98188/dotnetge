using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace DotNetGE.Shaders.Build;

/// <summary>
/// The Shader reflection generator (ADR 0009, ADR 0022). For every <c>*.shader.json</c> additional file (the reflection the Shader Compiler writes) it
/// emits one class: the bind group layouts and vertex buffer layouts as RHI descriptors, constants for the host-shareable structure layouts, the pure
/// Variant selector, the name of each Variant's SPIR-V resource, and an <c>[assembly: RequireFeature]</c> for every Feature the Shader declares, so the
/// Launcher generator (<c>DNGELG001</c>) checks them against the linked Backends at build time.
/// </summary>
/// <remarks>
/// The generator does not reference the RHI: it emits fully qualified names and reads the <c>Feature</c> enum from the compilation, as the Launcher
/// generator does. Nothing is generated when the compilation does not reference the RHI.
/// </remarks>
[Generator(LanguageNames.CSharp)]
public sealed class ShaderLayoutGenerator : IIncrementalGenerator
{
    private const string RhiNamespace = "DotNetGE.Rhi";
    private const string Suffix = ".shader.json";
    private const int SupportedVersion = 1;

    /// <summary>A reflection file that is not valid JSON or has no usable shape.</summary>
    internal static readonly DiagnosticDescriptor InvalidReflection = new(
        "DNGESG001",
        "The shader reflection file cannot be read",
        "The reflection file '{0}' is not usable: {1}",
        "DotNetGE.Shaders",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    /// <summary>A Feature name in the reflection that the RHI's Feature enum does not have.</summary>
    internal static readonly DiagnosticDescriptor UnknownFeature = new(
        "DNGESG002",
        "The shader names a Feature the RHI does not have",
        "The Shader '{0}' names the Feature '{1}', which is not a member of DotNetGE.Rhi.Feature",
        "DotNetGE.Shaders",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var features = context.CompilationProvider.Select(static (compilation, _) => FeatureMap.From(compilation));
        var files = context.AdditionalTextsProvider
            .Where(static text => text.Path.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase))
            .Combine(context.AnalyzerConfigOptionsProvider)
            .Select(static (pair, cancellation) =>
            {
                pair.Right.GetOptions(pair.Left).TryGetValue("build_metadata.AdditionalFiles.Namespace", out var ns);
                pair.Right.GlobalOptions.TryGetValue("build_property.RootNamespace", out var root);
                return new InputFile(pair.Left.Path, pair.Left.GetText(cancellation)?.ToString() ?? string.Empty, string.IsNullOrWhiteSpace(ns) ? (string.IsNullOrWhiteSpace(root) ? "GeneratedShaders" : root!) : ns!);
            });

        var outcomes = files.Combine(features).Select(static (pair, _) => Generate(pair.Left, pair.Right));
        context.RegisterSourceOutput(outcomes, static (production, outcome) =>
        {
            foreach (var diagnostic in outcome.Diagnostics)
            {
                production.ReportDiagnostic(Diagnostic.Create(diagnostic.Descriptor, Location.None, [.. diagnostic.Arguments]));
            }

            if (outcome.Source is not null)
            {
                production.AddSource(outcome.HintName, SourceText.From(outcome.Source, Encoding.UTF8));
            }
        });
    }

    /// <summary>Generates the source for one reflection file; public for the tests, which run it without a compilation.</summary>
    internal static Outcome Generate(InputFile file, FeatureMap features)
    {
        if (!features.HasRhi)
        {
            return Outcome.Nothing;
        }

        JsonValue json;
        try
        {
            json = MiniJson.Parse(file.Text);
        }
        catch (FormatException exception)
        {
            return Outcome.Failed(InvalidReflection, System.IO.Path.GetFileName(file.Path), exception.Message);
        }

        var name = json["name"].AsString();
        if (json.Kind != JsonKind.Object || name is null || json["version"].AsLong() != SupportedVersion)
        {
            return Outcome.Failed(InvalidReflection, System.IO.Path.GetFileName(file.Path), "expected a Shader reflection object of version " + SupportedVersion.ToString(CultureInfo.InvariantCulture));
        }

        var diagnostics = new List<OutcomeDiagnostic>();
        var emitter = new Emitter(name, file.Namespace, features, diagnostics);
        var source = emitter.Emit(json);
        return diagnostics.Count > 0
            ? new Outcome(null, string.Empty, [.. diagnostics])
            : new Outcome(source, Identifier.Pascal(name) + "Shader.g.cs", []);
    }

    internal sealed class InputFile(string path, string text, string ns) : IEquatable<InputFile>
    {
        public string Path { get; } = path;

        public string Text { get; } = text;

        public string Namespace { get; } = ns;

        public bool Equals(InputFile? other) => other is not null && Path == other.Path && Text == other.Text && Namespace == other.Namespace;

        public override bool Equals(object? obj) => Equals(obj as InputFile);

        public override int GetHashCode() => Text.GetHashCode();
    }

    internal sealed class OutcomeDiagnostic(DiagnosticDescriptor descriptor, string[] arguments)
    {
        public DiagnosticDescriptor Descriptor { get; } = descriptor;

        public string[] Arguments { get; } = arguments;
    }

    /// <summary>The members of the RHI's <c>Feature</c> enum by kebab-case name, read from the compilation.</summary>
    internal sealed class FeatureMap : IEquatable<FeatureMap>
    {
        public static readonly FeatureMap None = new(false, new Dictionary<string, string>(StringComparer.Ordinal));

        private FeatureMap(bool hasRhi, Dictionary<string, string> members)
        {
            HasRhi = hasRhi;
            Members = members;
        }

        public bool HasRhi { get; }

        public Dictionary<string, string> Members { get; }

        public static FeatureMap From(Compilation compilation)
        {
            var type = compilation.GetTypeByMetadataName(RhiNamespace + ".Feature");
            if (type is null || compilation.GetTypeByMetadataName(RhiNamespace + ".BindGroupLayoutDescriptor") is null)
            {
                return None;
            }

            var members = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var field in type.GetMembers().OfType<IFieldSymbol>())
            {
                if (field.HasConstantValue)
                {
                    members[Kebab(field.Name)] = field.Name;
                }
            }

            return new FeatureMap(true, members);
        }

        /// <summary>The kebab-case name of a Feature member; mirrors <c>FeatureNames.ToName</c> and the Launcher generator, and a test keeps them in step.</summary>
        public static string Kebab(string member)
        {
            switch (member)
            {
                case "Depth32FloatStencil8":
                    return "depth32float-stencil8";
                case "Rg11B10UfloatRenderable":
                    return "rg11b10ufloat-renderable";
            }

            var builder = new StringBuilder(member.Length + 4);
            for (var i = 0; i < member.Length; i++)
            {
                var c = member[i];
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

        public bool Equals(FeatureMap? other) =>
            other is not null && HasRhi == other.HasRhi && Members.Count == other.Members.Count && Members.All(m => other.Members.TryGetValue(m.Key, out var v) && v == m.Value);

        public override bool Equals(object? obj) => Equals(obj as FeatureMap);

        public override int GetHashCode() => Members.Count;
    }

    /// <summary>The generator's result for one file, with value equality so an unchanged result does not re-run the output step.</summary>
    internal sealed class Outcome(string? source, string hintName, ImmutableArray<OutcomeDiagnostic> diagnostics) : IEquatable<Outcome>
    {
        public static readonly Outcome Nothing = new(null, string.Empty, []);

        public string? Source { get; } = source;

        public string HintName { get; } = hintName;

        public ImmutableArray<OutcomeDiagnostic> Diagnostics { get; } = diagnostics;

        public static Outcome Failed(DiagnosticDescriptor descriptor, params string[] arguments) => new(null, string.Empty, [new OutcomeDiagnostic(descriptor, arguments)]);

        public bool Equals(Outcome? other) => other is not null
            && Source == other.Source
            && HintName == other.HintName
            && Diagnostics.Length == other.Diagnostics.Length
            && Diagnostics.Zip(other.Diagnostics, (a, b) => a.Descriptor.Id == b.Descriptor.Id && a.Arguments.SequenceEqual(b.Arguments)).All(same => same);

        public override bool Equals(object? obj) => Equals(obj as Outcome);

        public override int GetHashCode() => Source?.GetHashCode() ?? 0;
    }

    private sealed class Emitter(string name, string ns, FeatureMap features, List<OutcomeDiagnostic> diagnostics)
    {
        private const string Rhi = "global::" + RhiNamespace + ".";
        private readonly StringBuilder _out = new();
        private int _indent;

        public string Emit(JsonValue json)
        {
            var className = Identifier.Pascal(name) + "Shader";
            var variants = json["variants"].Items;
            var required = json["required"].Items.Select(i => i.AsString() ?? string.Empty).ToList();
            var variantNames = variants.Select(v => Identifier.Pascal(v["name"].AsString() ?? "Default")).ToList();

            Line("// <auto-generated/>");
            Line("// Generated by DotNetGE.Shaders.Build from the reflection of the Shader '" + name + "' (ADR 0009, ADR 0022). Do not edit.");
            Line("#nullable enable");
            Line();

            foreach (var feature in required)
            {
                AppendRequirement(feature, optional: false);
            }

            foreach (var optional in json["optional"].Items)
            {
                AppendRequirement(optional["feature"].AsString() ?? string.Empty, optional: true);
            }

            if (required.Count > 0 || json["optional"].Items.Count > 0)
            {
                Line();
            }

            Line("namespace " + ns);
            Open();
            Line("/// <summary>The generated layouts, Variant selector and SPIR-V resource names of the Shader '" + Xml(name) + "'.</summary>");
            Line("internal static partial class " + className);
            Open();
            Line("/// <summary>The Shader's name.</summary>");
            Line("public const string Name = " + Literal(name) + ";");
            Line();

            EmitVariants(variants, variantNames, required, className);
            EmitEntryPoints(json["entryPoints"].Items);
            EmitBindGroups(json["bindGroups"].Items);
            EmitStructs(json["structs"].Items);

            Close();
            Close();
            return _out.ToString();
        }

        private void AppendRequirement(string feature, bool optional)
        {
            if (!features.Members.TryGetValue(feature, out var member))
            {
                diagnostics.Add(new OutcomeDiagnostic(UnknownFeature, [name, feature]));
                return;
            }

            Line("[assembly: " + Rhi + "RequireFeature(" + Rhi + "Feature." + member + (optional ? ", Optional = true" : string.Empty) + ")]");
        }

        private void EmitVariants(IReadOnlyList<JsonValue> variants, List<string> variantNames, List<string> required, string className)
        {
            Line("/// <summary>The Variants, most capable first: the first one whose Features are all present is the one to use (ADR 0022).</summary>");
            Line("public enum Variant");
            Open();
            for (var i = 0; i < variantNames.Count; i++)
            {
                Line(variantNames[i] + " = " + i.ToString(CultureInfo.InvariantCulture) + ",");
            }

            Close();
            Line();

            Line("/// <summary>Chooses the Variant for a device: the first Variant whose optional Features the device has. It is a pure function of <paramref name=\"features\"/>.</summary>");
            Line("public static Variant Select(" + Rhi + "FeatureSet features)");
            Open();
            Line("if (features is null)");
            Open();
            Line("throw new global::System.ArgumentNullException(nameof(features));");
            Close();
            Line();
            var unconditional = false;
            for (var i = 0; i < variants.Count && !unconditional; i++)
            {
                var optional = variants[i]["features"].Items
                    .Select(f => f.AsString() ?? string.Empty)
                    .Where(f => !required.Contains(f))
                    .Select(f => features.Members.TryGetValue(f, out var m) ? m : null)
                    .Where(m => m is not null)
                    .ToList();
                if (optional.Count == 0)
                {
                    Line("return Variant." + variantNames[i] + ";");
                    unconditional = true;
                }
                else
                {
                    Line("if (" + string.Join(" && ", optional.Select(m => "features.Has(" + Rhi + "Feature." + m + ")")) + ")");
                    Open();
                    Line("return Variant." + variantNames[i] + ";");
                    Close();
                    Line();
                }
            }

            if (!unconditional)
            {
                Line("throw new global::System.InvalidOperationException(" + Literal("No Variant of the Shader '" + name + "' fits the device.") + ");");
            }

            Close();
            Line();

            Line("/// <summary>The Variant's name as the Shader declares it.</summary>");
            Line("public static string VariantName(Variant variant) => variant switch");
            Open();
            for (var i = 0; i < variantNames.Count; i++)
            {
                Line("Variant." + variantNames[i] + " => " + Literal(variants[i]["name"].AsString() ?? variantNames[i]) + ",");
            }

            Line("_ => throw new global::System.ArgumentOutOfRangeException(nameof(variant)),");
            _indent--;
            Line("};");
            Line();

            Line("/// <summary>The name of the embedded resource that holds the Variant's SPIR-V module.</summary>");
            Line("public static string SpirvResourceName(Variant variant) => Name + \".\" + VariantName(variant) + \".spv\";");
            Line();

            Line("/// <summary>Reads the Variant's SPIR-V module from the assembly's embedded resources.</summary>");
            Line("public static byte[] LoadSpirv(Variant variant)");
            Open();
            Line("var resource = SpirvResourceName(variant);");
            Line("using var stream = typeof(" + className + ").Assembly.GetManifestResourceStream(resource)");
            Line("    ?? throw new global::System.InvalidOperationException(\"The assembly has no embedded resource '\" + resource + \"'.\");");
            Line("var bytes = new byte[stream.Length];");
            Line("var read = 0;");
            Line("while (read < bytes.Length)");
            Open();
            Line("var count = stream.Read(bytes, read, bytes.Length - read);");
            Line("if (count == 0)");
            Open();
            Line("throw new global::System.InvalidOperationException(\"The resource '\" + resource + \"' ended early.\");");
            Close();
            Line();
            Line("read += count;");
            Close();
            Line();
            Line("return bytes;");
            Close();
            Line();
        }

        private void EmitEntryPoints(IReadOnlyList<JsonValue> entries)
        {
            foreach (var entry in entries)
            {
                var entryName = entry["name"].AsString() ?? string.Empty;
                var pascal = Identifier.Pascal(entryName);
                var stage = entry["stage"].AsString();
                Line("/// <summary>The name of the " + Xml(stage ?? "entry") + " entry point '" + Xml(entryName) + "'.</summary>");
                Line("public const string " + pascal + "Entry = " + Literal(entryName) + ";");
                Line();
                if (stage == "Vertex")
                {
                    EmitVertexLayout(entry, pascal);
                }

                if (stage == "Compute" && entry["workgroupSize"].Items.Count == 3)
                {
                    var size = entry["workgroupSize"].Items;
                    Line("/// <summary>The workgroup size of '" + Xml(entryName) + "'.</summary>");
                    Line("public static (uint X, uint Y, uint Z) " + pascal + "WorkgroupSize => (" + string.Join(", ", size.Select(s => s.AsLong().ToString(CultureInfo.InvariantCulture) + "u")) + ");");
                    Line();
                }
            }
        }

        private void EmitVertexLayout(JsonValue entry, string pascal)
        {
            Line("/// <summary>The vertex buffer layout of '" + Xml(entry["name"].AsString() ?? string.Empty) + "' for one tightly packed interleaved buffer, attributes in location order.</summary>");
            Line("public static " + Rhi + "VertexBufferLayout " + pascal + "VertexLayout { get; } = new " + Rhi + "VertexBufferLayout(");
            _indent++;
            var offset = 0L;
            var attributes = new List<string>();
            foreach (var input in entry["inputs"].Items)
            {
                var format = input["format"].AsString();
                if (format is null)
                {
                    continue;
                }

                attributes.Add("new " + Rhi + "VertexAttribute(" + Rhi + "VertexFormat." + format + ", " + offset.ToString(CultureInfo.InvariantCulture) + "UL, " + input["location"].AsLong().ToString(CultureInfo.InvariantCulture) + "u)");
                offset += input["size"].AsLong();
            }

            Line(offset.ToString(CultureInfo.InvariantCulture) + "UL,");
            if (attributes.Count == 0)
            {
                Line("new " + Rhi + "VertexAttribute[0]);");
            }
            else
            {
                Line("new " + Rhi + "VertexAttribute[]");
                Line("{");
                _indent++;
                foreach (var attribute in attributes)
                {
                    Line(attribute + ",");
                }

                _indent--;
                Line("});");
            }

            _indent--;
            Line();
        }

        private void EmitBindGroups(IReadOnlyList<JsonValue> groups)
        {
            var highest = groups.Count == 0 ? -1 : (int)groups.Max(g => g["group"].AsLong());
            Line("/// <summary>The bind group layouts by group number; a group the Shader does not use is empty.</summary>");
            Line("public static global::System.Collections.Generic.IReadOnlyList<" + Rhi + "BindGroupLayoutDescriptor> BindGroupLayouts { get; } = new " + Rhi + "BindGroupLayoutDescriptor[]");
            Line("{");
            _indent++;
            for (var group = 0; group <= highest; group++)
            {
                var found = groups.FirstOrDefault(g => g["group"].AsLong() == group);
                Line("new " + Rhi + "BindGroupLayoutDescriptor(");
                _indent++;
                if (found is null)
                {
                    Line("new " + Rhi + "BindGroupLayoutEntry[0],");
                }
                else
                {
                    Line("new " + Rhi + "BindGroupLayoutEntry[]");
                    Line("{");
                    _indent++;
                    foreach (var binding in found["bindings"].Items)
                    {
                        var kind = binding["kind"].AsString() ?? "UniformBuffer";
                        var size = binding["minBindingSize"].AsLong();
                        Line(
                            "new " + Rhi + "BindGroupLayoutEntry(" + binding["binding"].AsLong().ToString(CultureInfo.InvariantCulture) + "u, "
                            + Stages(binding["stages"].Items) + ", " + Rhi + "BindingKind." + kind + ", false, " + size.ToString(CultureInfo.InvariantCulture) + "UL),");
                    }

                    _indent--;
                    Line("},");
                }

                Line(Literal(name + " group " + group.ToString(CultureInfo.InvariantCulture)) + "),");
                _indent--;
            }

            _indent--;
            Line("};");
        }

        private string Stages(IReadOnlyList<JsonValue> stages)
        {
            var names = stages.Select(s => s.AsString()).Where(s => s is "Vertex" or "Fragment" or "Compute").ToList();
            return names.Count == 0
                ? Rhi + "ShaderStage.None"
                : string.Join(" | ", names.Select(s => Rhi + "ShaderStage." + s));
        }

        private void EmitStructs(IReadOnlyList<JsonValue> structs)
        {
            foreach (var structure in structs)
            {
                Line();
                var structName = structure["name"].AsString() ?? "Struct";
                Line("/// <summary>The host-shareable layout of the WGSL structure '" + Xml(structName) + "'.</summary>");
                Line("public static class " + Identifier.Pascal(structName) + "Layout");
                Open();
                Line("/// <summary>The size in bytes, rounded up to the alignment.</summary>");
                Line("public const int Size = " + structure["size"].AsLong().ToString(CultureInfo.InvariantCulture) + ";");
                Line();
                Line("/// <summary>The alignment in bytes.</summary>");
                Line("public const int Align = " + structure["align"].AsLong().ToString(CultureInfo.InvariantCulture) + ";");
                foreach (var member in structure["members"].Items)
                {
                    var pascal = Identifier.Pascal(member["name"].AsString() ?? "Member");
                    Line();
                    Line("/// <summary>The byte offset of '" + Xml(member["name"].AsString() ?? string.Empty) + "'.</summary>");
                    Line("public const int " + pascal + "Offset = " + member["offset"].AsLong().ToString(CultureInfo.InvariantCulture) + ";");
                    Line();
                    Line("/// <summary>The byte size of '" + Xml(member["name"].AsString() ?? string.Empty) + "'.</summary>");
                    Line("public const int " + pascal + "Size = " + member["size"].AsLong().ToString(CultureInfo.InvariantCulture) + ";");
                }

                Close();
            }
        }

        private void Line(string text = "")
        {
            if (text.Length > 0)
            {
                _out.Append(' ', _indent * 4).Append(text);
            }

            _out.Append('\n');
        }

        private void Open()
        {
            Line("{");
            _indent++;
        }

        private void Close()
        {
            _indent--;
            Line("}");
        }

        private static string Xml(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

        private static string Literal(string text)
        {
            var builder = new StringBuilder("\"");
            foreach (var c in text)
            {
                switch (c)
                {
                    case '"': builder.Append("\\\""); break;
                    case '\\': builder.Append("\\\\"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '\r': builder.Append("\\r"); break;
                    case '\t': builder.Append("\\t"); break;
                    default:
                        if (c < ' ')
                        {
                            builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            builder.Append(c);
                        }

                        break;
                }
            }

            return builder.Append('"').ToString();
        }
    }
}

/// <summary>Turns names from WGSL (snake_case, kebab-case) into C# identifiers.</summary>
internal static class Identifier
{
    public static string Pascal(string name)
    {
        var builder = new StringBuilder(name.Length);
        var upper = true;
        foreach (var c in name)
        {
            if (!char.IsLetterOrDigit(c))
            {
                upper = true;
                continue;
            }

            builder.Append(upper ? char.ToUpperInvariant(c) : c);
            upper = false;
        }

        if (builder.Length == 0)
        {
            return "_";
        }

        return char.IsDigit(builder[0]) ? "_" + builder : builder.ToString();
    }
}

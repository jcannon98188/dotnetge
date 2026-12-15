using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DotNetGE.Shaders.Compiler;

/// <summary>The shape of a reflected type.</summary>
public enum ReflectedShape
{
    /// <summary>A scalar (an atomic reflects as its element).</summary>
    Scalar,

    /// <summary>A vector.</summary>
    Vector,

    /// <summary>A matrix.</summary>
    Matrix,

    /// <summary>An array, fixed or runtime-sized.</summary>
    Array,

    /// <summary>A structure; see <see cref="ShaderReflection.Structs"/>.</summary>
    Struct,
}

/// <summary>A type of a uniform or storage buffer, with the layout WGSL gives it.</summary>
public sealed class ReflectedType
{
    internal ReflectedType(string wgsl, ReflectedShape shape, int size, int align)
    {
        Wgsl = wgsl;
        Shape = shape;
        Size = size;
        Align = align;
    }

    /// <summary>The type in WGSL syntax.</summary>
    public string Wgsl { get; }

    /// <summary>The shape.</summary>
    public ReflectedShape Shape { get; }

    /// <summary>The size in bytes; for a runtime-sized array, the size of one element.</summary>
    public int Size { get; }

    /// <summary>The alignment in bytes.</summary>
    public int Align { get; }

    /// <summary>The scalar type (<c>f32</c>, <c>u32</c>, <c>i32</c>, <c>f16</c>, <c>bool</c>) of a scalar, vector or matrix.</summary>
    public string? Element { get; internal init; }

    /// <summary>The number of components of a vector, or the number of rows of a matrix.</summary>
    public int Rows { get; internal init; }

    /// <summary>The number of columns of a matrix.</summary>
    public int Columns { get; internal init; }

    /// <summary>The element count of a fixed-size array; <c>null</c> for a runtime-sized one.</summary>
    public int? Count { get; internal init; }

    /// <summary>The distance between the elements of an array.</summary>
    public int Stride { get; internal init; }

    /// <summary>The element type of an array.</summary>
    public ReflectedType? ElementType { get; internal init; }

    /// <summary>The name of a structure.</summary>
    public string? StructName { get; internal init; }

    internal string Signature => Wgsl + "|" + Shape + "|" + Size + "|" + Align;
}

/// <summary>A member of a reflected structure.</summary>
public sealed class ReflectedMember
{
    internal ReflectedMember(string name, int offset, int size, ReflectedType type)
    {
        Name = name;
        Offset = offset;
        Size = size;
        Type = type;
    }

    /// <summary>The member name.</summary>
    public string Name { get; }

    /// <summary>The byte offset in the structure.</summary>
    public int Offset { get; }

    /// <summary>The byte size (a runtime-sized array member reports the size of one element).</summary>
    public int Size { get; }

    /// <summary>The type.</summary>
    public ReflectedType Type { get; }
}

/// <summary>A structure that appears in a uniform or storage buffer.</summary>
public sealed class ReflectedStruct
{
    internal ReflectedStruct(string name, int size, int align, IReadOnlyList<ReflectedMember> members)
    {
        Name = name;
        Size = size;
        Align = align;
        Members = members;
    }

    /// <summary>The structure name.</summary>
    public string Name { get; }

    /// <summary>The size in bytes, rounded up to the alignment.</summary>
    public int Size { get; }

    /// <summary>The alignment in bytes.</summary>
    public int Align { get; }

    /// <summary>The members in declaration order.</summary>
    public IReadOnlyList<ReflectedMember> Members { get; }

    internal string Signature => Name + "|" + Size + "|" + Align + "|" + string.Join(";", Members.Select(m => m.Name + "@" + m.Offset + ":" + m.Type.Signature));
}

/// <summary>What a resource is, with the numbering of the RHI's <c>BindingKind</c>.</summary>
public enum ReflectedBindingKind
{
    /// <summary>A uniform buffer.</summary>
    UniformBuffer = 1,

    /// <summary>A read-write storage buffer.</summary>
    StorageBuffer = 2,

    /// <summary>A read-only storage buffer.</summary>
    ReadOnlyStorageBuffer = 3,

    /// <summary>A sampler or comparison sampler.</summary>
    Sampler = 4,

    /// <summary>A sampled, multisampled or depth texture.</summary>
    SampledTexture = 5,

    /// <summary>A storage texture.</summary>
    StorageTexture = 6,
}

/// <summary>The texture details of a texture binding.</summary>
public sealed class ReflectedTexture
{
    internal ReflectedTexture(string dimension, string sampleType, bool multisampled, string? format, string? access)
    {
        Dimension = dimension;
        SampleType = sampleType;
        Multisampled = multisampled;
        Format = format;
        Access = access;
    }

    /// <summary>The view dimension: <c>1d</c>, <c>2d</c>, <c>2d-array</c>, <c>3d</c>, <c>cube</c> or <c>cube-array</c>.</summary>
    public string Dimension { get; }

    /// <summary>The sample type: <c>float</c>, <c>uint</c>, <c>sint</c> or <c>depth</c>.</summary>
    public string SampleType { get; }

    /// <summary>True for a multisampled texture.</summary>
    public bool Multisampled { get; }

    /// <summary>The texel format of a storage texture.</summary>
    public string? Format { get; }

    /// <summary>The access of a storage texture: <c>read</c>, <c>write</c> or <c>read-write</c>.</summary>
    public string? Access { get; }

    internal string Signature => Dimension + "|" + SampleType + "|" + Multisampled + "|" + Format + "|" + Access;
}

/// <summary>A resource binding of the Shader.</summary>
public sealed class ReflectedBinding
{
    internal ReflectedBinding(int group, int binding, string name, ReflectedBindingKind kind, ShaderStage[] stages)
    {
        Group = group;
        Binding = binding;
        Name = name;
        Kind = kind;
        Stages = stages;
    }

    /// <summary>The bind group.</summary>
    public int Group { get; }

    /// <summary>The binding number in the group.</summary>
    public int Binding { get; }

    /// <summary>The variable name.</summary>
    public string Name { get; }

    /// <summary>What the resource is.</summary>
    public ReflectedBindingKind Kind { get; }

    /// <summary>The stages whose entry points use the resource, in stage order.</summary>
    public IReadOnlyList<ShaderStage> Stages { get; internal set; }

    /// <summary>The type of a buffer binding.</summary>
    public ReflectedType? Type { get; internal init; }

    /// <summary>The smallest buffer that can be bound: the size of the type, counting one element of a runtime-sized array.</summary>
    public long MinBindingSize { get; internal init; }

    /// <summary>The details of a texture binding.</summary>
    public ReflectedTexture? Texture { get; internal init; }

    /// <summary>True for a comparison sampler.</summary>
    public bool Comparison { get; internal init; }

    internal string Signature => Kind + "|" + Type?.Signature + "|" + MinBindingSize + "|" + Texture?.Signature + "|" + Comparison;
}

/// <summary>The bindings of one bind group, in binding order.</summary>
public sealed class ReflectedBindGroup
{
    internal ReflectedBindGroup(int group, IReadOnlyList<ReflectedBinding> bindings)
    {
        Group = group;
        Bindings = bindings;
    }

    /// <summary>The group number.</summary>
    public int Group { get; }

    /// <summary>The bindings in binding order.</summary>
    public IReadOnlyList<ReflectedBinding> Bindings { get; }
}

/// <summary>A vertex input of a vertex entry point.</summary>
public sealed class ReflectedVertexInput
{
    internal ReflectedVertexInput(int location, string name, string wgsl, string? format, int size)
    {
        Location = location;
        Name = name;
        Wgsl = wgsl;
        Format = format;
        Size = size;
    }

    /// <summary>The <c>@location</c>.</summary>
    public int Location { get; }

    /// <summary>The parameter or member name.</summary>
    public string Name { get; }

    /// <summary>The type in WGSL syntax.</summary>
    public string Wgsl { get; }

    /// <summary>The name of the RHI's <c>VertexFormat</c> that carries the type, or <c>null</c> when none does.</summary>
    public string? Format { get; }

    /// <summary>The size in bytes of the attribute in a tightly packed vertex.</summary>
    public int Size { get; }

    internal string Signature => Location + "|" + Wgsl;
}

/// <summary>A user output of a fragment entry point.</summary>
public sealed class ReflectedOutput
{
    internal ReflectedOutput(int location, int? blendSource, string wgsl)
    {
        Location = location;
        BlendSource = blendSource;
        Wgsl = wgsl;
    }

    /// <summary>The <c>@location</c>.</summary>
    public int Location { get; }

    /// <summary>The <c>@blend_src</c> index of a dual-source output.</summary>
    public int? BlendSource { get; }

    /// <summary>The type in WGSL syntax.</summary>
    public string Wgsl { get; }

    internal string Signature => Location + "|" + BlendSource + "|" + Wgsl;
}

/// <summary>An entry point of the Shader.</summary>
public sealed class ReflectedEntryPoint
{
    internal ReflectedEntryPoint(string name, ShaderStage stage, IReadOnlyList<int>? workgroupSize, IReadOnlyList<ReflectedVertexInput> inputs, IReadOnlyList<ReflectedOutput> outputs)
    {
        Name = name;
        Stage = stage;
        WorkgroupSize = workgroupSize;
        Inputs = inputs;
        Outputs = outputs;
    }

    /// <summary>The function name, which is the entry point's name in the SPIR-V module.</summary>
    public string Name { get; }

    /// <summary>The stage.</summary>
    public ShaderStage Stage { get; }

    /// <summary>The workgroup size of a compute entry point.</summary>
    public IReadOnlyList<int>? WorkgroupSize { get; }

    /// <summary>The user inputs of a vertex entry point, in location order (built-in values are not attributes).</summary>
    public IReadOnlyList<ReflectedVertexInput> Inputs { get; }

    /// <summary>The user outputs of a fragment entry point, in location order.</summary>
    public IReadOnlyList<ReflectedOutput> Outputs { get; }

    /// <summary>
    /// What Variants must agree on. Fragment outputs are left out on purpose: a Variant may write more of them (dual-source blending), and the pipeline's
    /// colour targets then differ with the Variant; the reflection reports the first, most capable Variant's outputs.
    /// </summary>
    internal string Signature =>
        Name + "|" + Stage + "|" + (WorkgroupSize is null ? string.Empty : string.Join(",", WorkgroupSize)) + "|" + string.Join(";", Inputs.Select(i => i.Signature));
}

/// <summary>A Variant as the generated selector sees it.</summary>
public sealed class ReflectedVariant
{
    internal ReflectedVariant(string name, IReadOnlyList<string> toggles, IReadOnlyList<string> features)
    {
        Name = name;
        Toggles = toggles;
        Features = features;
    }

    /// <summary>The Variant name.</summary>
    public string Name { get; }

    /// <summary>The toggles the Variant turns on.</summary>
    public IReadOnlyList<string> Toggles { get; }

    /// <summary>Every Feature the Variant needs, in kebab-case.</summary>
    public IReadOnlyList<string> Features { get; }
}

/// <summary>
/// What the generator and the Backends need to know about a built Shader (ADR 0022): its Variants, entry points, bind group layouts, vertex inputs and
/// the host-shareable structures. The layout is the union over the Variants; Variants that disagree about a resource are a build error.
/// </summary>
public sealed class ShaderReflection
{
    /// <summary>The version of the JSON form.</summary>
    public const int JsonVersion = 1;

    internal ShaderReflection(
        string name,
        IReadOnlyList<string> required,
        IReadOnlyList<OptionalFeature> optional,
        IReadOnlyList<ReflectedVariant> variants,
        IReadOnlyList<ReflectedEntryPoint> entryPoints,
        IReadOnlyList<ReflectedBindGroup> bindGroups,
        IReadOnlyList<ReflectedStruct> structs)
    {
        Name = name;
        RequiredFeatures = required;
        OptionalFeatures = optional;
        Variants = variants;
        EntryPoints = entryPoints;
        BindGroups = bindGroups;
        Structs = structs;
    }

    /// <summary>The Shader's name.</summary>
    public string Name { get; }

    /// <summary>The Features of <c>#require</c>.</summary>
    public IReadOnlyList<string> RequiredFeatures { get; }

    /// <summary>The Features of <c>#optional</c> with their toggles.</summary>
    public IReadOnlyList<OptionalFeature> OptionalFeatures { get; }

    /// <summary>The Variants, most capable first.</summary>
    public IReadOnlyList<ReflectedVariant> Variants { get; }

    /// <summary>The entry points.</summary>
    public IReadOnlyList<ReflectedEntryPoint> EntryPoints { get; }

    /// <summary>The bind groups that have a binding, in group order.</summary>
    public IReadOnlyList<ReflectedBindGroup> BindGroups { get; }

    /// <summary>The structures of uniform and storage buffers, each after the structures it contains.</summary>
    public IReadOnlyList<ReflectedStruct> Structs { get; }

    /// <summary>The reflection as JSON (the form the Roslyn generator reads), with a stable layout: the same Shader always writes the same bytes.</summary>
    public string ToJson()
    {
        using var stream = new System.IO.MemoryStream();
        var options = new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, NewLine = "\n" };
        using (var json = new Utf8JsonWriter(stream, options))
        {
            Write(json);
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    private void Write(Utf8JsonWriter json)
    {
        json.WriteStartObject();
        json.WriteNumber("version", JsonVersion);
        json.WriteString("name", Name);
        WriteStrings(json, "required", RequiredFeatures);
        json.WriteStartArray("optional");
        foreach (var optional in OptionalFeatures)
        {
            json.WriteStartObject();
            json.WriteString("feature", optional.Feature);
            json.WriteString("toggle", optional.Toggle);
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteStartArray("variants");
        foreach (var variant in Variants)
        {
            json.WriteStartObject();
            json.WriteString("name", variant.Name);
            WriteStrings(json, "toggles", variant.Toggles);
            WriteStrings(json, "features", variant.Features);
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteStartArray("entryPoints");
        foreach (var entry in EntryPoints)
        {
            json.WriteStartObject();
            json.WriteString("name", entry.Name);
            json.WriteString("stage", entry.Stage.ToString());
            if (entry.WorkgroupSize is { } size)
            {
                json.WriteStartArray("workgroupSize");
                foreach (var dimension in size)
                {
                    json.WriteNumberValue(dimension);
                }

                json.WriteEndArray();
            }

            json.WriteStartArray("inputs");
            foreach (var input in entry.Inputs)
            {
                json.WriteStartObject();
                json.WriteNumber("location", input.Location);
                json.WriteString("name", input.Name);
                json.WriteString("type", input.Wgsl);
                if (input.Format is not null)
                {
                    json.WriteString("format", input.Format);
                }

                json.WriteNumber("size", input.Size);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteStartArray("outputs");
            foreach (var output in entry.Outputs)
            {
                json.WriteStartObject();
                json.WriteNumber("location", output.Location);
                if (output.BlendSource is { } blend)
                {
                    json.WriteNumber("blendSource", blend);
                }

                json.WriteString("type", output.Wgsl);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteStartArray("bindGroups");
        foreach (var group in BindGroups)
        {
            json.WriteStartObject();
            json.WriteNumber("group", group.Group);
            json.WriteStartArray("bindings");
            foreach (var binding in group.Bindings)
            {
                json.WriteStartObject();
                json.WriteNumber("binding", binding.Binding);
                json.WriteString("name", binding.Name);
                json.WriteString("kind", binding.Kind.ToString());
                json.WriteStartArray("stages");
                foreach (var stage in binding.Stages)
                {
                    json.WriteStringValue(stage.ToString());
                }

                json.WriteEndArray();
                if (binding.Type is { } type)
                {
                    json.WritePropertyName("type");
                    WriteType(json, type);
                    json.WriteNumber("minBindingSize", binding.MinBindingSize);
                }

                if (binding.Texture is { } texture)
                {
                    json.WriteStartObject("texture");
                    json.WriteString("dimension", texture.Dimension);
                    json.WriteString("sampleType", texture.SampleType);
                    json.WriteBoolean("multisampled", texture.Multisampled);
                    if (texture.Format is not null)
                    {
                        json.WriteString("format", texture.Format);
                    }

                    if (texture.Access is not null)
                    {
                        json.WriteString("access", texture.Access);
                    }

                    json.WriteEndObject();
                }

                if (binding.Kind == ReflectedBindingKind.Sampler)
                {
                    json.WriteBoolean("comparison", binding.Comparison);
                }

                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteStartArray("structs");
        foreach (var structure in Structs)
        {
            json.WriteStartObject();
            json.WriteString("name", structure.Name);
            json.WriteNumber("size", structure.Size);
            json.WriteNumber("align", structure.Align);
            json.WriteStartArray("members");
            foreach (var member in structure.Members)
            {
                json.WriteStartObject();
                json.WriteString("name", member.Name);
                json.WriteNumber("offset", member.Offset);
                json.WriteNumber("size", member.Size);
                json.WritePropertyName("type");
                WriteType(json, member.Type);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteEndObject();
    }

    private static void WriteStrings(Utf8JsonWriter json, string name, IEnumerable<string> values)
    {
        json.WriteStartArray(name);
        foreach (var value in values)
        {
            json.WriteStringValue(value);
        }

        json.WriteEndArray();
    }

    private static void WriteType(Utf8JsonWriter json, ReflectedType type)
    {
        json.WriteStartObject();
        json.WriteString("wgsl", type.Wgsl);
        json.WriteString("shape", type.Shape.ToString().ToLowerInvariant());
        json.WriteNumber("size", type.Size);
        json.WriteNumber("align", type.Align);
        if (type.Element is not null)
        {
            json.WriteString("element", type.Element);
        }

        switch (type.Shape)
        {
            case ReflectedShape.Vector:
                json.WriteNumber("rows", type.Rows);
                break;
            case ReflectedShape.Matrix:
                json.WriteNumber("columns", type.Columns);
                json.WriteNumber("rows", type.Rows);
                break;
            case ReflectedShape.Array:
                if (type.Count is { } count)
                {
                    json.WriteNumber("count", count);
                }

                json.WriteNumber("stride", type.Stride);
                json.WritePropertyName("elementType");
                WriteType(json, type.ElementType!);
                break;
            case ReflectedShape.Struct:
                json.WriteString("struct", type.StructName);
                break;
        }

        json.WriteEndObject();
    }
}

/// <summary>Builds the <see cref="ShaderReflection"/> of a Shader from the IR of each of its Variants.</summary>
internal static class ShaderReflector
{
    private static readonly Dictionary<string, string> s_vertexFormats = new(StringComparer.Ordinal)
    {
        ["f32"] = "Float32",
        ["vec2<f32>"] = "Float32x2",
        ["vec3<f32>"] = "Float32x3",
        ["vec4<f32>"] = "Float32x4",
        ["u32"] = "Uint32",
    };

    public static ShaderReflection Reflect(
        string name,
        IReadOnlyList<string> required,
        IReadOnlyList<OptionalFeature> optional,
        IReadOnlyList<ShaderVariant> variants,
        List<ShaderDiagnostic> diagnostics)
    {
        var entryPoints = new List<ReflectedEntryPoint>();
        var bindings = new SortedDictionary<(int Group, int Binding), ReflectedBinding>();
        var structs = new List<ReflectedStruct>();
        var reported = new HashSet<string>(StringComparer.Ordinal);

        void Inconsistent(SourceSpan span, string message)
        {
            if (reported.Add(message))
            {
                diagnostics.Add(new ShaderDiagnostic(Diagnostics.InconsistentVariantLayout, span, message));
            }
        }

        for (var v = 0; v < variants.Count; v++)
        {
            var variant = variants[v];
            if (variant.Module is not { } module)
            {
                continue;
            }

            var found = new List<ReflectedEntryPoint>();
            foreach (var entry in module.EntryPoints)
            {
                found.Add(ReflectEntry(entry, diagnostics, reported));
                foreach (var resource in entry.Resources)
                {
                    var binding = ReflectBinding(resource, entry.Stage, structs);
                    if (binding is null)
                    {
                        continue;
                    }

                    var key = (binding.Group, binding.Binding);
                    if (!bindings.TryGetValue(key, out var existing))
                    {
                        bindings[key] = binding;
                    }
                    else if (existing.Signature != binding.Signature || existing.Name != binding.Name)
                    {
                        Inconsistent(
                            resource.Span,
                            "The Variant '" + variant.Name + "' declares the resource '" + binding.Name + "' at @group(" + binding.Group + ") @binding(" + binding.Binding
                            + ") differently from an earlier Variant ('" + existing.Name + "', " + existing.Kind + ").");
                    }
                    else
                    {
                        existing.Stages = existing.Stages.Union(binding.Stages).OrderBy(s => s).ToArray();
                    }
                }
            }

            if (v == 0 || entryPoints.Count == 0)
            {
                entryPoints.AddRange(found);
            }
            else if (!found.Select(e => e.Signature).SequenceEqual(entryPoints.Select(e => e.Signature), StringComparer.Ordinal))
            {
                Inconsistent(
                    module.EntryPoints.FirstOrDefault()?.Function.Span ?? new SourceSpan(0, 0, 1, 1),
                    "The Variant '" + variant.Name + "' has different entry points, workgroup sizes or vertex inputs than the first Variant.");
            }
        }

        var groups = bindings.Values
            .GroupBy(b => b.Group)
            .OrderBy(g => g.Key)
            .Select(g => new ReflectedBindGroup(g.Key, g.OrderBy(b => b.Binding).ToArray()))
            .ToArray();
        var reflectedVariants = variants.Select(v => new ReflectedVariant(v.Name, v.Toggles, v.Features)).ToArray();
        return new ShaderReflection(name, required, optional, reflectedVariants, entryPoints, groups, structs);
    }

    private static ReflectedEntryPoint ReflectEntry(IrEntryPoint entry, List<ShaderDiagnostic> diagnostics, HashSet<string> reported)
    {
        var inputs = new List<ReflectedVertexInput>();
        if (entry.Stage == ShaderStage.Vertex)
        {
            foreach (var input in entry.Inputs.Where(i => i.Builtin is null && i.Location is not null).OrderBy(i => i.Location))
            {
                var wgsl = SpellType(input.Type);
                s_vertexFormats.TryGetValue(wgsl, out var format);
                if (format is null && reported.Add("vertex:" + entry.Name + ":" + input.Location))
                {
                    diagnostics.Add(new ShaderDiagnostic(
                        Diagnostics.UnsupportedVertexInput,
                        entry.Function.Span,
                        "The vertex input '" + input.Name + "' of '" + entry.Name + "' has the type " + wgsl + ", which no vertex format carries; use f32, vec2<f32>, vec3<f32>, vec4<f32> or u32."));
                }

                inputs.Add(new ReflectedVertexInput(input.Location!.Value, input.Name, wgsl, format, Types.SizeOf(input.Type)));
            }
        }

        var outputs = new List<ReflectedOutput>();
        if (entry.Stage == ShaderStage.Fragment)
        {
            foreach (var output in entry.Outputs.Where(o => o.Builtin is null && o.Location is not null).OrderBy(o => o.Location).ThenBy(o => o.BlendSrc))
            {
                outputs.Add(new ReflectedOutput(output.Location!.Value, output.BlendSrc, SpellType(output.Type)));
            }
        }

        return new ReflectedEntryPoint(entry.Name, entry.Stage, entry.WorkgroupSize, inputs, outputs);
    }

    private static ReflectedBinding? ReflectBinding(IrVariable resource, ShaderStage stage, List<ReflectedStruct> structs)
    {
        if (resource.Group is not { } group || resource.Binding is not { } binding)
        {
            return null;
        }

        var stages = new[] { stage };
        switch (resource.Space)
        {
            case AddressSpace.Uniform or AddressSpace.Storage:
                {
                    var kind = resource.Space == AddressSpace.Uniform
                        ? ReflectedBindingKind.UniformBuffer
                        : resource.Access == AccessMode.Read ? ReflectedBindingKind.ReadOnlyStorageBuffer : ReflectedBindingKind.StorageBuffer;
                    return new ReflectedBinding(group, binding, resource.Name, kind, stages)
                    {
                        Type = DescribeType(resource.Type, structs),
                        MinBindingSize = Types.SizeOf(resource.Type),
                    };
                }

            case AddressSpace.Handle when resource.Type is SamplerType sampler:
                return new ReflectedBinding(group, binding, resource.Name, ReflectedBindingKind.Sampler, stages) { Comparison = sampler.Comparison };
            case AddressSpace.Handle when resource.Type is TextureType texture:
                {
                    var storage = texture.Kind == TextureKind.Storage;
                    return new ReflectedBinding(group, binding, resource.Name, storage ? ReflectedBindingKind.StorageTexture : ReflectedBindingKind.SampledTexture, stages)
                    {
                        Texture = new ReflectedTexture(
                            DimensionName(texture.Dimension),
                            SampleType(texture),
                            texture.Kind is TextureKind.Multisampled or TextureKind.DepthMultisampled,
                            texture.Format,
                            storage ? AccessName(texture.Access) : null),
                    };
                }

            default:
                return null;
        }
    }

    private static string DimensionName(TextureDimension dimension) => dimension switch
    {
        TextureDimension.D1 => "1d",
        TextureDimension.D2 => "2d",
        TextureDimension.D2Array => "2d-array",
        TextureDimension.D3 => "3d",
        TextureDimension.Cube => "cube",
        _ => "cube-array",
    };

    private static string AccessName(AccessMode access) => access switch
    {
        AccessMode.Read => "read",
        AccessMode.Write => "write",
        _ => "read-write",
    };

    private static string SampleType(TextureType texture)
    {
        if (texture.Kind is TextureKind.Depth or TextureKind.DepthMultisampled)
        {
            return "depth";
        }

        return texture.SampledType?.Key switch
        {
            "u32" => "uint",
            "i32" => "sint",
            _ => "float",
        };
    }

    /// <summary>The type in WGSL syntax: a structure by its name, everything else as the type's own spelling.</summary>
    private static string SpellType(IrType type) => type switch
    {
        StructType structure => structure.Name,
        ArrayType array => "array<" + SpellType(array.Element) + (array.Count is { } count ? ", " + count : string.Empty) + ">",
        AtomicType atomic => "atomic<" + SpellType(atomic.Element) + ">",
        _ => type.ToString(),
    };

    private static ReflectedType DescribeType(IrType type, List<ReflectedStruct> structs)
    {
        var size = Types.SizeOf(type);
        var align = Types.AlignOf(type);
        switch (type)
        {
            case AtomicType atomic:
                return new ReflectedType(SpellType(type), ReflectedShape.Scalar, size, align) { Element = atomic.Element.ToString() };
            case ScalarType scalar:
                return new ReflectedType(SpellType(type), ReflectedShape.Scalar, size, align) { Element = scalar.ToString() };
            case VectorType vector:
                return new ReflectedType(SpellType(type), ReflectedShape.Vector, size, align) { Element = vector.Element.ToString(), Rows = vector.Size };
            case MatrixType matrix:
                return new ReflectedType(SpellType(type), ReflectedShape.Matrix, size, align) { Element = matrix.Element.ToString(), Columns = matrix.Columns, Rows = matrix.Rows };
            case ArrayType array:
                return new ReflectedType(SpellType(type), ReflectedShape.Array, size, align)
                {
                    Count = array.Count,
                    Stride = Types.ArrayStride(array),
                    ElementType = DescribeType(array.Element, structs),
                };
            case StructType structure:
                {
                    if (!structs.Any(s => s.Name == structure.Name))
                    {
                        var members = structure.Members.Select(m => new ReflectedMember(m.Name, m.Offset, m.Size, DescribeType(m.Type, structs))).ToArray();
                        structs.Add(new ReflectedStruct(structure.Name, structure.Size, structure.Align, members));
                    }

                    return new ReflectedType(structure.Name, ReflectedShape.Struct, size, align) { StructName = structure.Name };
                }

            default:
                return new ReflectedType(SpellType(type), ReflectedShape.Scalar, size, align);
        }
    }
}

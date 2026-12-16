using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace DotNetGE.Rhi.CommandStream.Generators;

/// <summary>
/// Generates everything that must agree about the Command Stream layout (ADR 0021) from the one <c>command-stream.schema</c> file: the C# layout
/// table the writer and the decoder check against, a typed C# encoder with one method per record, and the JS decoder-and-dispatch module the
/// browser Backend's executor imports (carried as a constant so the generator, which cannot do file IO, can hand it to a build step and a test).
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class CommandStreamGenerator : IIncrementalGenerator
{
    private const string SchemaFileName = "command-stream.schema";

    internal static readonly DiagnosticDescriptor BadField = new(
        "DNGECS001", "A schema field is malformed", "Line {0}: {1}", "DotNetGE.Rhi.CommandStream", DiagnosticSeverity.Error, isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor BadRecord = new(
        "DNGECS002", "A schema record is malformed", "Line {0}: {1}", "DotNetGE.Rhi.CommandStream", DiagnosticSeverity.Error, isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor DuplicateOpcode = new(
        "DNGECS003", "An opcode or name is declared twice", "Line {0}: {1}", "DotNetGE.Rhi.CommandStream", DiagnosticSeverity.Error, isEnabledByDefault: true);

    internal static readonly DiagnosticDescriptor DuplicateField = new(
        "DNGECS004", "A field name is declared twice in one record", "Line {0}: {1}", "DotNetGE.Rhi.CommandStream", DiagnosticSeverity.Error, isEnabledByDefault: true);

    private static readonly string[] Keywords =
    [
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue", "decimal", "default", "delegate", "do",
        "double", "else", "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in", "int",
        "interface", "internal", "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out", "override", "params", "private", "protected",
        "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw",
        "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual", "void", "volatile", "while",
    ];

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var schemas = context.AdditionalTextsProvider
            .Where(static text => text.Path.EndsWith(SchemaFileName, StringComparison.Ordinal))
            .Select(static (text, cancellation) => Parse(text.GetText(cancellation)?.ToString() ?? string.Empty))
            .Collect();

        context.RegisterSourceOutput(schemas, static (production, parsed) =>
        {
            foreach (var schema in parsed)
            {
                foreach (var error in schema.Errors)
                {
                    production.ReportDiagnostic(Diagnostic.Create(error.Descriptor, Location.None, error.Line, error.Message));
                }

                if (schema.Errors.Length > 0)
                {
                    continue;
                }

                production.AddSource("CommandSchema.g.cs", SourceText.From(EmitSchema(schema.Records), Encoding.UTF8));
                production.AddSource("CommandStreamEncoding.g.cs", SourceText.From(EmitEncoding(schema.Records), Encoding.UTF8));
                production.AddSource("CommandStreamJs.g.cs", SourceText.From(EmitJsConstant(schema.Records), Encoding.UTF8));
            }
        });
    }

    private enum Kind
    {
        U32,
        U64,
        F32,
        Utf8,
        Bytes,
        U32Array,
        U64Array,
        F32Array,
        Handle,
        HandleArray,
    }

    private sealed record Field(string Name, Kind Kind);

    private sealed record Record(int Code, string Name, ImmutableArray<Field> Fields);

    private sealed record SchemaError(DiagnosticDescriptor Descriptor, int Line, string Message);

    private sealed record Schema(ImmutableArray<Record> Records, ImmutableArray<SchemaError> Errors);

    private static Schema Parse(string text)
    {
        var records = ImmutableArray.CreateBuilder<Record>();
        var errors = ImmutableArray.CreateBuilder<SchemaError>();
        var lines = text.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var number = i + 1;
            var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var code) || code is < 1 or > ushort.MaxValue)
            {
                errors.Add(new SchemaError(BadRecord, number, "expected '<opcode number> <Name> <field>:<type> ...' with an opcode number from 1 to 65535."));
                continue;
            }

            var fields = ImmutableArray.CreateBuilder<Field>();
            var ok = true;
            foreach (var part in parts.Skip(2))
            {
                var colon = part.IndexOf(':');
                if (colon <= 0 || !TryKind(part.Substring(colon + 1), out var kind))
                {
                    errors.Add(new SchemaError(BadField, number, $"'{part}' is not '<name>:<type>' with a type of u32, u64, f32, utf8, bytes, u32[], u64[], f32[], handle or handle[]."));
                    ok = false;
                    continue;
                }

                var name = part.Substring(0, colon);
                if (fields.Any(f => f.Name == name))
                {
                    errors.Add(new SchemaError(DuplicateField, number, $"'{name}' appears twice in {parts[1]}."));
                    ok = false;
                    continue;
                }

                fields.Add(new Field(name, kind));
            }

            if (records.Any(r => r.Code == code || r.Name == parts[1]))
            {
                errors.Add(new SchemaError(DuplicateOpcode, number, $"opcode {code} or name '{parts[1]}' is already declared."));
                ok = false;
            }

            if (ok)
            {
                records.Add(new Record(code, parts[1], fields.ToImmutable()));
            }
        }

        return new Schema(records.ToImmutable(), errors.ToImmutable());
    }

    private static bool TryKind(string type, out Kind kind)
    {
        switch (type)
        {
            case "u32": kind = Kind.U32; return true;
            case "u64": kind = Kind.U64; return true;
            case "f32": kind = Kind.F32; return true;
            case "utf8": kind = Kind.Utf8; return true;
            case "bytes": kind = Kind.Bytes; return true;
            case "u32[]": kind = Kind.U32Array; return true;
            case "u64[]": kind = Kind.U64Array; return true;
            case "f32[]": kind = Kind.F32Array; return true;
            case "handle": kind = Kind.Handle; return true;
            case "handle[]": kind = Kind.HandleArray; return true;
            default: kind = default; return false;
        }
    }

    private static string FieldKindName(Kind kind) => kind switch
    {
        Kind.U32 => "U32",
        Kind.U64 or Kind.Handle => "U64",
        Kind.F32 => "F32",
        Kind.Utf8 => "Utf8",
        Kind.Bytes => "Bytes",
        Kind.U32Array => "U32Array",
        Kind.U64Array or Kind.HandleArray => "U64Array",
        _ => "F32Array",
    };

    private static string ParameterType(Kind kind) => kind switch
    {
        Kind.U32 => "uint",
        Kind.U64 or Kind.Handle => "ulong",
        Kind.F32 => "float",
        Kind.Utf8 => "string?",
        Kind.Bytes => "global::System.ReadOnlySpan<byte>",
        Kind.U32Array => "global::System.ReadOnlySpan<uint>",
        Kind.U64Array or Kind.HandleArray => "global::System.ReadOnlySpan<ulong>",
        _ => "global::System.ReadOnlySpan<float>",
    };

    private static string Identifier(string name) => Array.IndexOf(Keywords, name) >= 0 ? "@" + name : name;

    private static string EmitSchema(ImmutableArray<Record> records)
    {
        var text = new StringBuilder();
        text.Append("// <auto-generated> from command-stream.schema by DotNetGE.Rhi.CommandStream.Generators; do not edit.\n");
        text.Append("#nullable enable\n\n");
        text.Append("namespace DotNetGE.Rhi.CommandStream;\n\n");
        text.Append("public static partial class CommandSchema\n{\n");
        foreach (var record in records)
        {
            text.Append("    private const int Check").Append(record.Name).Append(" = 1 / (Opcode.").Append(record.Name).Append(" == (Opcode)").Append(record.Code.ToString(CultureInfo.InvariantCulture)).Append(" ? 1 : 0);\n");
        }

        text.Append("\n    private static CommandSpec[] CreateSpecs() =>\n    [\n");
        foreach (var record in records)
        {
            text.Append("        Spec(Opcode.").Append(record.Name);
            foreach (var field in record.Fields)
            {
                text.Append(", (\"").Append(field.Name).Append("\", FieldKind.").Append(FieldKindName(field.Kind)).Append(')');
            }

            text.Append("),\n");
        }

        text.Append("    ];\n}\n");
        return text.ToString();
    }

    private static string EmitEncoding(ImmutableArray<Record> records)
    {
        var text = new StringBuilder();
        text.Append("// <auto-generated> from command-stream.schema by DotNetGE.Rhi.CommandStream.Generators; do not edit.\n");
        text.Append("#nullable enable\n\n");
        text.Append("namespace DotNetGE.Rhi.CommandStream;\n\n");
        text.Append("/// <summary>One typed method per Command Stream record: the only way a Backend writes the stream.</summary>\n");
        text.Append("public static class CommandStreamEncoding\n{\n");
        var first = true;
        foreach (var record in records)
        {
            if (!first)
            {
                text.Append('\n');
            }

            first = false;
            text.Append("    public static void ").Append(record.Name).Append("(this CommandStreamWriter writer");
            foreach (var field in record.Fields)
            {
                text.Append(", ").Append(ParameterType(field.Kind)).Append(' ').Append(Identifier(field.Name));
            }

            text.Append(") =>\n        writer.Begin(Opcode.").Append(record.Name).Append(')');
            foreach (var field in record.Fields)
            {
                text.Append('.').Append(FieldKindName(field.Kind)).Append('(').Append(Identifier(field.Name)).Append(')');
            }

            text.Append(".End();\n");
        }

        text.Append("}\n");
        return text.ToString();
    }

    private static string EmitJsConstant(ImmutableArray<Record> records) =>
        "// <auto-generated> from command-stream.schema by DotNetGE.Rhi.CommandStream.Generators; do not edit.\n\n"
        + "namespace DotNetGE.Rhi.CommandStream;\n\n"
        + "/// <summary>The JS decoder module for the browser Backend's executor, generated from the same schema as the encoder. The build copies it to <c>js/command-stream.g.mjs</c>.</summary>\n"
        + "public static class CommandStreamJs\n{\n    public const string Module = \"\"\"\n"
        + EmitJs(records)
        + "\"\"\";\n}\n";

    private static string EmitJs(ImmutableArray<Record> records)
    {
        var text = new StringBuilder();
        text.Append("// <auto-generated> from command-stream.schema by DotNetGE.Rhi.CommandStream.Generators; do not edit.\n");
        text.Append("// The Command Stream decoder (ADR 0021): little-endian 4-byte-aligned records, a u32 header of (length in words << 16 | opcode), fixed payloads.\n");
        text.Append("// u64 values decode to a Number (exact below 2^53); a handle decodes to its slot, or -1 for the null handle.\n\n");
        text.Append("const utf8 = new TextDecoder('utf-8', { fatal: true });\n\n");
        text.Append("export const Opcodes = Object.freeze({\n");
        foreach (var record in records)
        {
            text.Append("  ").Append(record.Name).Append(": ").Append(record.Code.ToString(CultureInfo.InvariantCulture)).Append(",\n");
        }

        text.Append("});\n\n");
        text.Append("export const OpcodeNames = Object.freeze({\n");
        foreach (var record in records)
        {
            text.Append("  ").Append(record.Code.ToString(CultureInfo.InvariantCulture)).Append(": '").Append(record.Name).Append("',\n");
        }

        text.Append("});\n\n");
        text.Append(JsReader);
        text.Append("\n/**\n * Decodes every record of a Frame stream and calls handlers[Name](...fields) for each, in order.\n");
        text.Append(" * Throws on an unknown opcode, a truncated or mis-sized record or bad text: a bad stream is fatal (ADR 0021).\n");
        text.Append(" * Blob fields (bytes) are views into the stream, valid only during the call.\n */\n");
        text.Append("export function decodeStream(bytes, handlers) {\n");
        text.Append("  if (bytes.byteLength % 4 !== 0) {\n    throw new Error(`The stream is ${bytes.byteLength} bytes, not a whole number of words.`);\n  }\n");
        text.Append("  const r = new Reader(bytes);\n  const end = bytes.byteLength;\n  let position = 0;\n  while (position < end) {\n");
        text.Append("    if (end - position < 4) {\n      throw new Error(`Truncated record header at byte ${position}.`);\n    }\n");
        text.Append("    const header = r.view.getUint32(position, true);\n    const opcode = header & 0xffff;\n    const words = header >>> 16;\n");
        text.Append("    if (words < 1 || position + words * 4 > end) {\n      throw new Error(`Record at byte ${position} claims ${words} words but fewer remain.`);\n    }\n");
        text.Append("    r.begin(position + 4, position + words * 4);\n    let handler;\n    switch (opcode) {\n");
        foreach (var record in records)
        {
            text.Append("      case ").Append(record.Code.ToString(CultureInfo.InvariantCulture)).Append(":\n");
            text.Append("        handler = handlers.").Append(record.Name).Append(";\n");
            text.Append("        if (handler === undefined) {\n          throw new Error('No handler for ").Append(record.Name).Append(".');\n        }\n\n");
            text.Append("        handler.call(handlers");
            foreach (var field in record.Fields)
            {
                text.Append(", r.").Append(ReaderMethod(field.Kind)).Append("()");
            }

            text.Append(");\n        break;\n");
        }

        text.Append("      default:\n        throw new Error(`Unknown opcode ${opcode} at byte ${position}.`);\n    }\n\n");
        text.Append("    r.finish(OpcodeNames[opcode], position);\n    position += words * 4;\n  }\n}\n");
        return text.ToString();
    }

    private static string ReaderMethod(Kind kind) => kind switch
    {
        Kind.U32 => "u32",
        Kind.U64 => "u64",
        Kind.F32 => "f32",
        Kind.Utf8 => "utf8",
        Kind.Bytes => "bytes",
        Kind.U32Array => "u32s",
        Kind.U64Array => "u64s",
        Kind.F32Array => "f32s",
        Kind.Handle => "handle",
        _ => "handles",
    };

    private const string JsReader =
        "class Reader {\n"
        + "  constructor(bytes) {\n"
        + "    this.data = bytes;\n"
        + "    this.view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);\n"
        + "    this.c = 0;\n"
        + "    this.stop = 0;\n"
        + "  }\n\n"
        + "  begin(start, stop) {\n    this.c = start;\n    this.stop = stop;\n  }\n\n"
        + "  finish(name, position) {\n"
        + "    if (this.c !== this.stop) {\n      throw new Error(`${name} at byte ${position} has ${this.stop - this.c} bytes beyond its schema.`);\n    }\n  }\n\n"
        + "  need(count) {\n"
        + "    if (count < 0 || this.c + count > this.stop) {\n      throw new Error('The record ends before the field does.');\n    }\n  }\n\n"
        + "  u32() {\n    this.need(4);\n    const value = this.view.getUint32(this.c, true);\n    this.c += 4;\n    return value;\n  }\n\n"
        + "  u64() {\n    this.need(8);\n    const value = this.view.getUint32(this.c, true) + this.view.getUint32(this.c + 4, true) * 4294967296;\n    this.c += 8;\n    return value;\n  }\n\n"
        + "  handle() {\n    this.need(8);\n    const low = this.view.getUint32(this.c, true);\n    const high = this.view.getUint32(this.c + 4, true);\n    this.c += 8;\n    return (low | high) === 0 ? -1 : low;\n  }\n\n"
        + "  f32() {\n    this.need(4);\n    const value = this.view.getFloat32(this.c, true);\n    this.c += 4;\n    return value;\n  }\n\n"
        + "  bytes() {\n    const length = this.u32();\n    const padded = (length + 3) & ~3;\n    this.need(padded);\n    const value = this.data.subarray(this.c, this.c + length);\n    this.c += padded;\n    return value;\n  }\n\n"
        + "  utf8() {\n    return utf8.decode(this.bytes());\n  }\n\n"
        + "  count(size) {\n    const count = this.u32();\n    this.need(count * size);\n    return count;\n  }\n\n"
        + "  u32s() {\n    const values = new Array(this.count(4));\n    for (let i = 0; i < values.length; i++) {\n      values[i] = this.u32();\n    }\n\n    return values;\n  }\n\n"
        + "  u64s() {\n    const values = new Array(this.count(8));\n    for (let i = 0; i < values.length; i++) {\n      values[i] = this.u64();\n    }\n\n    return values;\n  }\n\n"
        + "  handles() {\n    const values = new Array(this.count(8));\n    for (let i = 0; i < values.length; i++) {\n      values[i] = this.handle();\n    }\n\n    return values;\n  }\n\n"
        + "  f32s() {\n    const values = new Array(this.count(4));\n    for (let i = 0; i < values.length; i++) {\n      values[i] = this.f32();\n    }\n\n    return values;\n  }\n}\n";
}

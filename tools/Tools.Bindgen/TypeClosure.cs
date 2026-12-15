using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace DotNetGE.Tools.Bindgen;

/// <summary>
/// The types the bound functions and the listed types need. A struct or enum used by value (or listed in the config) is written out in full,
/// with everything its fields need; a struct only ever reached through pointers is written as an empty struct, a target for the pointer.
/// </summary>
internal sealed class TypeClosure
{
    private readonly Emitter _emitter;
    private readonly HashSet<string> _full = new(StringComparer.Ordinal);
    private readonly HashSet<string> _opaque = new(StringComparer.Ordinal);
    private readonly Queue<string> _pending = new();
    private readonly Dictionary<string, RecordLayout> _layouts = new(StringComparer.Ordinal);

    public TypeClosure(Emitter emitter) => _emitter = emitter;

    /// <summary>The C layout of a struct or union: its size, its alignment and where each bound field sits.</summary>
    internal sealed record RecordLayout(int Size, int Align, IReadOnlyList<(string Name, int Offset)> Offsets);

    /// <summary>Notes that <paramref name="type"/> is used by <paramref name="origin"/>.</summary>
    public void Add(CType type, string origin)
    {
        var resolved = _emitter.Resolve(type, origin);
        if (resolved.Record is null)
        {
            return;
        }

        if (resolved.ByValue || resolved.IsEnum)
        {
            Require(resolved.Record);
        }
        else
        {
            _opaque.Add(resolved.Record);
        }
    }

    /// <summary>A type the config lists: written in full.</summary>
    public void AddRoot(string name)
    {
        if (!_emitter.Model.Records.ContainsKey(name) && !_emitter.Model.Enums.ContainsKey(name))
        {
            throw new BindgenException($"The config binds type '{name}', but no header declares it.");
        }

        Require(name);
    }

    private void Require(string name)
    {
        if (_full.Add(name))
        {
            _pending.Enqueue(name);
        }
    }

    /// <summary>Follows the fields of every needed struct to the types they need, until nothing new turns up.</summary>
    public void Close()
    {
        while (_pending.Count > 0)
        {
            var name = _pending.Dequeue();
            if (_emitter.Model.Records.TryGetValue(name, out var record) && record.Defined)
            {
                foreach (var field in Fields(record))
                {
                    Add(field.Type, name + "." + field.Name);
                }
            }
        }
    }

    private IEnumerable<CField> Fields(CRecord record)
    {
        if (record.Problem is not null)
        {
            throw new BindgenException(record.Problem);
        }

        if (record.IsUnion && _emitter.Config.UnionMembers.TryGetValue(record.Name, out var wanted))
        {
            var missing = wanted.Where(w => record.Fields.All(f => f.Name != w)).ToList();
            if (missing.Count > 0)
            {
                throw new BindgenException($"The config binds member(s) {string.Join(", ", missing)} of union {record.Name}, which the header does not have.");
            }

            return record.Fields.Where(f => wanted.Contains(f.Name));
        }

        return record.Fields;
    }

    private IEnumerable<string> Names() => _full.Union(_opaque).Order(StringComparer.Ordinal);

    /// <summary>The C# text of every needed type, in name order.</summary>
    public string EmitTypes()
    {
        Close();
        var text = new StringBuilder();
        foreach (var name in Names())
        {
            text.Append('\n');
            if (_emitter.Model.Enums.TryGetValue(name, out var e))
            {
                EmitEnum(text, e);
            }
            else if (_emitter.Model.Records.TryGetValue(name, out var record) && record.Defined && _full.Contains(name))
            {
                EmitRecord(text, record);
            }
            else
            {
                Text.Lines(text, 0, $"/// <summary>The native <c>{name}</c>, an opaque handle: only ever used through pointers.</summary>");
                Text.Lines(text, 0, $"public struct {name}");
                Text.Lines(text, 0, "{");
                Text.Lines(text, 0, "}");
            }
        }

        return text.ToString();
    }

    private void EmitEnum(StringBuilder text, CEnum e)
    {
        var values = _emitter.EnumValues(e);
        var underlying = values.Any(v => v.Value < 0) ? "int" : "uint";
        Text.Lines(text, 0, $"/// <summary>The native <c>{e.Name}</c>.</summary>");
        Text.Lines(text, 0, $"public enum {e.Name} : {underlying}");
        Text.Lines(text, 0, "{");
        foreach (var (name, value) in values)
        {
            Text.Lines(text, 1, $"{name} = {value.ToString(CultureInfo.InvariantCulture)},");
        }

        Text.Lines(text, 0, "}");
    }

    private void EmitRecord(StringBuilder text, CRecord record)
    {
        var layout = LayoutOf(record.Name);
        Text.Lines(text, 0, $"/// <summary>The native <c>{record.Name}</c>, {(record.IsUnion ? "a union" : "a struct")} laid out as C lays it out ({layout.Size} bytes).</summary>");
        Text.Lines(text, 0, record.IsUnion ? $"[StructLayout(LayoutKind.Explicit, Size = {layout.Size.ToString(CultureInfo.InvariantCulture)})]" : "[StructLayout(LayoutKind.Sequential)]");
        Text.Lines(text, 0, $"public unsafe struct {record.Name}");
        Text.Lines(text, 0, "{");
        foreach (var field in Fields(record))
        {
            var prefix = record.IsUnion ? "[FieldOffset(0)] " : string.Empty;
            Text.Lines(text, 1, $"{prefix}public {FieldDeclaration(record, field)};");
        }

        Text.Lines(text, 0, "}");
    }

    private string FieldDeclaration(CRecord record, CField field)
    {
        var resolved = _emitter.Resolve(field.Type, record.Name + "." + field.Name);
        var name = Emitter.EscapeName(field.Name);
        if (field.ArrayLength is null)
        {
            return resolved.CSharp + " " + name;
        }

        return "fixed " + resolved.CSharp + " " + name + "[" + ArrayCount(record, field).ToString(CultureInfo.InvariantCulture) + "]";
    }

    private int ArrayCount(CRecord record, CField field)
    {
        var resolved = _emitter.Resolve(field.Type, record.Name + "." + field.Name);
        if (resolved.Record is not null || resolved.CSharp.Contains('*', StringComparison.Ordinal) || resolved.CSharp is "nint" or "nuint")
        {
            throw new BindgenException($"{record.Name}.{field.Name} is an array of something other than a plain number, which this generator does not bind.");
        }

        return (int)_emitter.Evaluate(field.ArrayLength!).Value;
    }

    /// <summary>The C layout (x64: pointers are eight bytes) of a struct or union, with the natural alignment padding C inserts.</summary>
    internal RecordLayout LayoutOf(string name)
    {
        if (_layouts.TryGetValue(name, out var known))
        {
            return known;
        }

        var record = _emitter.Model.Records[name];
        var offsets = new List<(string, int)>();
        var size = 0;
        var align = 1;
        foreach (var field in Fields(record))
        {
            var resolved = _emitter.Resolve(field.Type, name + "." + field.Name);
            int fieldSize;
            int fieldAlign;
            if (resolved.Record is not null && resolved.ByValue && !resolved.IsEnum)
            {
                var nested = LayoutOf(resolved.Record);
                fieldSize = nested.Size;
                fieldAlign = nested.Align;
            }
            else
            {
                fieldSize = resolved.Size;
                fieldAlign = resolved.Align;
            }

            if (field.ArrayLength is not null)
            {
                fieldSize *= ArrayCount(record, field);
            }

            align = Math.Max(align, fieldAlign);
            if (record.IsUnion)
            {
                offsets.Add((field.Name, 0));
                size = Math.Max(size, fieldSize);
            }
            else
            {
                var offset = RoundUp(size, fieldAlign);
                offsets.Add((field.Name, offset));
                size = offset + fieldSize;
            }
        }

        var layout = new RecordLayout(RoundUp(size, align), align, offsets);
        _layouts[name] = layout;
        return layout;
    }

    private static int RoundUp(int value, int align) => (value + align - 1) / align * align;

    /// <summary>The test class that checks every bound struct's C# layout against <see cref="LayoutOf"/>.</summary>
    public string EmitLayout(BindgenConfig config)
    {
        Close();
        var text = new StringBuilder(Text.Header(config));
        text.Append("\nusing System.Collections.Generic;\nusing ").Append(config.Namespace).Append(";\n\nnamespace ").Append(config.Namespace).Append(".Tests;\n\n");
        text.Append("/// <summary>The C size and field offsets of every bound struct and union, as the generator computed them from the headers.</summary>\n");
        text.Append("internal static unsafe class ").Append(config.ClassName).Append("Layout\n{\n");
        Text.Lines(text, 1, "/// <summary>Compares each C# struct with its C layout; returns one line per difference (none when they agree).</summary>");
        Text.Lines(text, 1, "public static List<string> Verify()");
        Text.Lines(text, 1, "{");
        Text.Lines(text, 2, "var failures = new List<string>();");
        foreach (var name in Names().Where(n => _full.Contains(n) && _emitter.Model.Records.TryGetValue(n, out var r) && r.Defined))
        {
            var record = _emitter.Model.Records[name];
            var layout = LayoutOf(name);
            Text.Lines(text, 2, "{");
            Text.Lines(text, 3, $"var value = new {name}();");
            Text.Lines(text, 3, $"Check(failures, \"{name}\", sizeof({name}), {layout.Size.ToString(CultureInfo.InvariantCulture)});");
            foreach (var (fieldName, offset) in layout.Offsets)
            {
                var field = record.Fields.First(f => f.Name == fieldName);
                var access = Emitter.EscapeName(fieldName);
                var address = field.ArrayLength is null ? $"(byte*)&value.{access}" : $"(byte*)value.{access}";
                Text.Lines(text, 3, $"Check(failures, \"{name}.{fieldName}\", (int)({address} - (byte*)&value), {offset.ToString(CultureInfo.InvariantCulture)});");
            }

            Text.Lines(text, 2, "}");
        }

        Text.Lines(text, 2, "return failures;");
        Text.Lines(text, 1, "}");
        text.Append('\n');
        Text.Lines(text, 1, "private static void Check(List<string> failures, string what, int actual, int expected)");
        Text.Lines(text, 1, "{");
        Text.Lines(text, 2, "if (actual != expected)");
        Text.Lines(text, 2, "{");
        Text.Lines(text, 3, "failures.Add(what + \": C# has \" + actual + \", C has \" + expected);");
        Text.Lines(text, 2, "}");
        Text.Lines(text, 1, "}");
        text.Append("}\n");
        return text.ToString();
    }
}

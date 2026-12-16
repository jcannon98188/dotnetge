using System;
using System.Collections.Generic;

namespace DotNetGE.Rhi.CommandStream;

/// <summary>The wire type of one payload field.</summary>
public enum FieldKind
{
    /// <summary>One 32-bit word.</summary>
    U32,

    /// <summary>Two words, low word first (a handle crosses unchanged).</summary>
    U64,

    /// <summary>One word holding IEEE-754 single bits.</summary>
    F32,

    /// <summary>A word with the byte length, then UTF-8 bytes padded to a word boundary.</summary>
    Utf8,

    /// <summary>A word with the byte length, then the bytes padded to a word boundary.</summary>
    Bytes,

    /// <summary>A word with the element count, then that many words.</summary>
    U32Array,

    /// <summary>A word with the element count, then that many two-word elements.</summary>
    U64Array,

    /// <summary>A word with the element count, then that many single-precision words.</summary>
    F32Array,
}

/// <summary>One named payload field of a record.</summary>
public readonly record struct FieldSpec(string Name, FieldKind Kind);

/// <summary>The payload layout of one opcode: an ordered list of named, typed fields.</summary>
public sealed class CommandSpec
{
    internal CommandSpec(Opcode opcode, params FieldSpec[] fields)
    {
        Opcode = opcode;
        Name = opcode.ToString();
        Fields = fields;
    }

    /// <summary>The opcode.</summary>
    public Opcode Opcode { get; }

    /// <summary>The opcode's name, as dumps and test failures print it.</summary>
    public string Name { get; }

    /// <summary>The payload fields in wire order.</summary>
    public IReadOnlyList<FieldSpec> Fields { get; }

    /// <summary>Index of the field called <paramref name="name"/>, or -1.</summary>
    public int IndexOf(string name)
    {
        for (var i = 0; i < Fields.Count; i++)
        {
            if (string.Equals(Fields[i].Name, name, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }
}

/// <summary>
/// The single source of the Command Stream layout (ADR 0021): the writer checks every field against it and the decoder reads by it.
/// The table itself (<c>CreateSpecs</c>) is generated from <c>command-stream.schema</c>, which also generates the typed encoder and the JS decoder.
/// </summary>
public static partial class CommandSchema
{
    private static readonly CommandSpec[] Specs = CreateSpecs();

    private static readonly Dictionary<Opcode, CommandSpec> ByOpcode = Index();

    /// <summary>Every opcode's layout.</summary>
    public static IReadOnlyList<CommandSpec> All => Specs;

    /// <summary>Looks up an opcode's layout; false for a number that is not an opcode.</summary>
    public static bool TryGet(ushort opcode, out CommandSpec spec)
    {
        if (ByOpcode.TryGetValue((Opcode)opcode, out var found))
        {
            spec = found;
            return true;
        }

        spec = null!;
        return false;
    }

    /// <summary>Looks up an opcode's layout.</summary>
    public static CommandSpec Get(Opcode opcode) =>
        ByOpcode.TryGetValue(opcode, out var spec) ? spec : throw new ArgumentOutOfRangeException(nameof(opcode), opcode, "Not a Command Stream opcode.");

    private static CommandSpec Spec(Opcode opcode, params (string Name, FieldKind Kind)[] fields)
    {
        var specs = new FieldSpec[fields.Length];
        for (var i = 0; i < fields.Length; i++)
        {
            specs[i] = new FieldSpec(fields[i].Name, fields[i].Kind);
        }

        return new CommandSpec(opcode, specs);
    }

    private static Dictionary<Opcode, CommandSpec> Index()
    {
        var map = new Dictionary<Opcode, CommandSpec>();
        foreach (var spec in Specs)
        {
            map.Add(spec.Opcode, spec);
        }

        return map;
    }
}

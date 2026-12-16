using System;
using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Shaders.Compiler.Dxil;

// A minimal typed SSA model of LLVM 3.7 IR: just what DXIL uses (the dialect DXC's validator reads). The DXIL emitter builds it from the compiler's own
// IR and the bitcode writer serializes it; nothing here knows WGSL.

/// <summary>The kinds of LLVM type the DXIL dialect uses.</summary>
internal enum LlvmKind
{
    Void,
    I1,
    I8,
    I16,
    I32,
    I64,
    Half,
    Float,
    Double,
    Ptr,
    Func,
    Struct,
    Vector,
    Array,
    Meta,
}

/// <summary>An LLVM type; <see cref="LlvmTypes"/> interns them so reference equality is type equality.</summary>
internal sealed class LlvmType
{
    private static int s_serial;

    public readonly int Serial = System.Threading.Interlocked.Increment(ref s_serial);
    public LlvmKind Kind;
    public LlvmType? Elem;
    public int Count;
    public LlvmType? Ret;
    public List<LlvmType> Params = [];
    public string? Name;
    public List<LlvmType> Elems = [];
    public int Id = -1;

    public bool IsInt => Kind is LlvmKind.I1 or LlvmKind.I8 or LlvmKind.I16 or LlvmKind.I32 or LlvmKind.I64;

    public bool IsFloat => Kind is LlvmKind.Half or LlvmKind.Float or LlvmKind.Double;

    public int Bits => Kind switch
    {
        LlvmKind.I1 => 1,
        LlvmKind.I8 => 8,
        LlvmKind.I16 or LlvmKind.Half => 16,
        LlvmKind.I32 or LlvmKind.Float => 32,
        LlvmKind.I64 or LlvmKind.Double => 64,
        _ => 0,
    };
}

/// <summary>The interning table of a module's types.</summary>
internal sealed class LlvmTypes
{
    private readonly Dictionary<string, LlvmType> _by = [];

    public List<LlvmType> All { get; } = [];

    public LlvmType Get(LlvmKind kind) => Intern("k" + kind, () => new LlvmType { Kind = kind });

    public LlvmType Ptr(LlvmType elem) => Intern("p" + Key(elem), () => new LlvmType { Kind = LlvmKind.Ptr, Elem = elem });

    public LlvmType Arr(int count, LlvmType elem) => Intern($"a{count}x{Key(elem)}", () => new LlvmType { Kind = LlvmKind.Array, Count = count, Elem = elem });

    public LlvmType Func(LlvmType ret, List<LlvmType> parameters) =>
        Intern($"f{Key(ret)}({string.Join(",", parameters.Select(Key))})", () => new LlvmType { Kind = LlvmKind.Func, Ret = ret, Params = parameters });

    public LlvmType Struct(string name, params LlvmType[] elements) => Intern("n" + name, () => new LlvmType { Kind = LlvmKind.Struct, Name = name, Elems = [.. elements] });

    public LlvmType Anonymous(params LlvmType[] elements) => Intern("s{" + string.Join(",", elements.Select(Key)) + "}", () => new LlvmType { Kind = LlvmKind.Struct, Elems = [.. elements] });

    private static string Key(LlvmType t) => t.Kind == LlvmKind.Struct && t.Name is not null
        ? "n" + t.Name
        : t.Kind switch
        {
            LlvmKind.Ptr => "p" + Key(t.Elem!),
            LlvmKind.Vector => $"v{t.Count}x{Key(t.Elem!)}",
            LlvmKind.Array => $"a{t.Count}x{Key(t.Elem!)}",
            LlvmKind.Func => $"f{Key(t.Ret!)}({string.Join(",", t.Params.Select(Key))})",
            LlvmKind.Struct => "s{" + string.Join(",", t.Elems.Select(Key)) + "}",
            _ => "k" + t.Kind,
        };

    private LlvmType Intern(string key, Func<LlvmType> make)
    {
        if (!_by.TryGetValue(key, out var type))
        {
            type = make();
            _by[key] = type;
            All.Add(type);
        }

        return type;
    }
}

/// <summary>A value: a constant, an argument, a function or an instruction result.</summary>
internal abstract class LlvmValue
{
    public LlvmType Type = null!;
    public int Id = -1;
}

internal enum ConstKind
{
    Int,
    Float,
    Null,
    Undef,
    Data,
}

internal sealed class LlvmConst : LlvmValue
{
    public ConstKind Kind;
    public long Int;
    public ulong Bits;
    public List<long> Data = [];
}

internal sealed class LlvmArg : LlvmValue
{
}

internal sealed class LlvmFunction : LlvmValue
{
    public string Name = string.Empty;
    public LlvmType FnType = null!;
    public bool IsDecl;
    public string Attrs = string.Empty;
    public List<LlvmArg> Args = [];
    public List<List<LlvmInst>> Blocks = [];
}

/// <summary>One instruction. <see cref="Op"/> is the LLVM mnemonic; <see cref="Sub"/> the binary opcode, cast opcode or predicate.</summary>
internal sealed class LlvmInst : LlvmValue
{
    public string Op = string.Empty;
    public LlvmValue[] Ops = [];
    public int Sub;
    public int Flags = 0;
    public LlvmFunction? Callee;
    public int[] Blocks = [];
    public LlvmType? Ty2;

    /// <summary>The branch conditions this instruction executes under (the emitter's structured nesting); only the view-id analysis reads it.</summary>
    public ControlNode? Control;

    public bool HasValue => Type is not null && Type.Kind != LlvmKind.Void;
}

/// <summary>One level of structured control: the condition of an enclosing branch and the level around it.</summary>
internal sealed class ControlNode
{
    public LlvmValue Cond = null!;
    public ControlNode? Parent;
}

internal abstract class Md
{
    public int Id = -1;
}

internal sealed class MdString : Md
{
    public string Text = string.Empty;
}

internal sealed class MdValue : Md
{
    public LlvmValue Value = null!;
}

internal sealed class MdNode : Md
{
    public List<Md?> Ops = [];
}

/// <summary>An LLVM module: its functions, constants and named metadata.</summary>
internal sealed class LlvmModule
{
    private readonly Dictionary<string, LlvmConst> _pool = [];
    private readonly Dictionary<string, MdString> _strings = [];
    private readonly Dictionary<LlvmValue, MdValue> _values = [];

    public LlvmTypes Types { get; } = new();

    public List<LlvmFunction> Functions { get; } = [];

    public List<(string Name, List<MdNode> Nodes)> Named { get; } = [];

    public string Triple { get; } = "dxil-ms-dx";

    public string DataLayout { get; } = "e-m:e-p:32:32-i1:32-i8:32-i16:32-i32:32-i64:64-f16:32-f32:32-f64:64-n8:16:32:64";

    public LlvmConst Int(LlvmType type, long value) => Pool($"i{type.Kind}{value}", () => new LlvmConst { Type = type, Kind = value == 0 ? ConstKind.Null : ConstKind.Int, Int = value });

    public LlvmConst Float(float value)
    {
        var bits = (ulong)(uint)BitConverter.SingleToInt32Bits(value);
        return Pool($"f{bits}", () => new LlvmConst { Type = Types.Get(LlvmKind.Float), Kind = bits == 0 ? ConstKind.Null : ConstKind.Float, Bits = bits });
    }

    public LlvmConst Undef(LlvmType type) => Pool($"u{type.Serial}", () => new LlvmConst { Type = type, Kind = ConstKind.Undef });

    public LlvmConst Null(LlvmType type) => Pool($"n{type.Serial}", () => new LlvmConst { Type = type, Kind = ConstKind.Null });

    public LlvmConst Data(LlvmType type, List<long> data) => Pool($"d{type.Serial}:{string.Join(",", data)}", () => new LlvmConst { Type = type, Kind = ConstKind.Data, Data = data });

    public MdString Str(string text)
    {
        if (!_strings.TryGetValue(text, out var md))
        {
            _strings[text] = md = new MdString { Text = text };
        }

        return md;
    }

    public MdValue Val(LlvmValue value)
    {
        if (!_values.TryGetValue(value, out var md))
        {
            _values[value] = md = new MdValue { Value = value };
        }

        return md;
    }

    public MdValue I32(long value) => Val(Int(Types.Get(LlvmKind.I32), value));

    public MdValue I64(long value) => Val(Int(Types.Get(LlvmKind.I64), value));

    public MdValue I1(bool value) => Val(Int(Types.Get(LlvmKind.I1), value ? 1 : 0));

    public static MdNode Node(params Md?[] ops) => new() { Ops = [.. ops] };

    private LlvmConst Pool(string key, Func<LlvmConst> make)
    {
        if (!_pool.TryGetValue(key, out var constant))
        {
            _pool[key] = constant = make();
        }

        return constant;
    }
}

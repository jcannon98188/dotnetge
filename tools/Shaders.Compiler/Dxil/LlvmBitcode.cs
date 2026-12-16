using System;
using System.Collections.Generic;
using System.Linq;

namespace DotNetGE.Shaders.Compiler.Dxil;

/// <summary>The LLVM bitstream encoder. It writes unabbreviated records throughout (valid LLVM, only larger than an optimizing writer's output).</summary>
internal sealed class BitStreamWriter
{
    private readonly List<byte> _bytes = [];
    private readonly Stack<(int LengthPosition, int Width)> _blocks = new();
    private uint _current;
    private int _used;
    private int _width = 2;

    public void Emit(ulong value, int count)
    {
        while (count > 0)
        {
            var take = Math.Min(count, 32 - _used);
            _current |= (uint)((value & ((1UL << take) - 1)) << _used);
            _used += take;
            value >>= take;
            count -= take;
            if (_used == 32)
            {
                _bytes.AddRange(BitConverter.GetBytes(_current));
                _current = 0;
                _used = 0;
            }
        }
    }

    public void Vbr(ulong value, int width)
    {
        var threshold = 1UL << (width - 1);
        while (value >= threshold)
        {
            Emit((value & (threshold - 1)) | threshold, width);
            value >>= width - 1;
        }

        Emit(value, width);
    }

    public void Align()
    {
        if (_used > 0)
        {
            _bytes.AddRange(BitConverter.GetBytes(_current));
            _current = 0;
            _used = 0;
        }
    }

    public void Enter(int id, int newWidth)
    {
        Emit(1, _width);
        Vbr((ulong)id, 8);
        Vbr((ulong)newWidth, 4);
        Align();
        _blocks.Push((_bytes.Count, _width));
        Emit(0, 32);
        _width = newWidth;
    }

    public void Exit()
    {
        Emit(0, _width);
        Align();
        var (position, width) = _blocks.Pop();
        var length = BitConverter.GetBytes((uint)((_bytes.Count - position - 4) / 4));
        for (var i = 0; i < 4; i++)
        {
            _bytes[position + i] = length[i];
        }

        _width = width;
    }

    public void Record(int code, params ulong[] operands) => Record(code, (IList<ulong>)operands);

    public void Record(int code, IList<ulong> operands)
    {
        Emit(3, _width);
        Vbr((ulong)code, 6);
        Vbr((ulong)operands.Count, 6);
        foreach (var operand in operands)
        {
            Vbr(operand, 6);
        }
    }

    public byte[] ToArray()
    {
        Align();
        return [.. _bytes];
    }
}

/// <summary>Serializes an <see cref="LlvmModule"/> as LLVM 3.7 bitcode, the encoding the DXIL container carries.</summary>
internal static class LlvmBitcode
{
    private static readonly Dictionary<string, int> s_attributeIds = new() { ["alwaysinline"] = 2, ["noduplicate"] = 12, ["noinline"] = 14, ["nounwind"] = 18, ["readnone"] = 20, ["readonly"] = 21 };

    private static readonly string[] s_metadataKinds =
    [
        "dbg", "tbaa", "prof", "fpmath", "range", "tbaa.struct", "invariant.load", "alias.scope", "noalias", "nontemporal", "llvm.mem.parallel_loop_access",
        "nonnull", "dereferenceable", "dereferenceable_or_null", "dx.temp", "dx.dbg.varlayout",
    ];

    private static ulong[] Chars(string text) => [.. text.Select(c => (ulong)c)];

    private static ulong ZigZag(long value) => value >= 0 ? (ulong)value << 1 : ((ulong)(-value) << 1) | 1;

    public static byte[] Write(LlvmModule module)
    {
        var types = new List<LlvmType>();
        void AddType(LlvmType? type)
        {
            if (type is null || type.Id >= 0)
            {
                return;
            }

            switch (type.Kind)
            {
                case LlvmKind.Ptr or LlvmKind.Vector or LlvmKind.Array:
                    AddType(type.Elem);
                    break;
                case LlvmKind.Func:
                    AddType(type.Ret);
                    foreach (var parameter in type.Params)
                    {
                        AddType(parameter);
                    }

                    break;
                case LlvmKind.Struct:
                    foreach (var element in type.Elems)
                    {
                        AddType(element);
                    }

                    break;
            }

            if (type.Id >= 0)
            {
                return;
            }

            type.Id = types.Count;
            types.Add(type);
        }

        foreach (var type in module.Types.All)
        {
            type.Id = -1;
        }

        var id = 0;
        foreach (var function in module.Functions)
        {
            function.Id = id++;
            AddType(function.FnType);
            AddType(function.Type);
        }

        var moduleConstants = new List<LlvmConst>();
        var moduleConstantSet = new HashSet<LlvmConst>();
        var metadata = new List<Md>();
        var metadataId = 0;
        void WalkMetadata(Md? md)
        {
            if (md is null || md.Id >= 0)
            {
                return;
            }

            switch (md)
            {
                case MdNode node:
                    md.Id = -2;
                    foreach (var op in node.Ops)
                    {
                        WalkMetadata(op);
                    }

                    break;
                case MdValue value:
                    AddType(value.Value.Type);
                    if (value.Value is LlvmConst constant && moduleConstantSet.Add(constant))
                    {
                        moduleConstants.Add(constant);
                    }

                    break;
            }

            md.Id = metadataId++;
            metadata.Add(md);
        }

        foreach (var (_, nodes) in module.Named)
        {
            foreach (var node in nodes)
            {
                WalkMetadata(node);
            }
        }

        foreach (var constant in moduleConstants)
        {
            AddType(constant.Type);
            constant.Id = id++;
        }

        var moduleValues = id;
        var localConstants = new Dictionary<LlvmFunction, List<LlvmConst>>();
        foreach (var function in module.Functions.Where(f => !f.IsDecl))
        {
            var local = new List<LlvmConst>();
            var seen = new HashSet<LlvmConst>();
            localConstants[function] = local;
            foreach (var instruction in function.Blocks.SelectMany(b => b))
            {
                AddType(instruction.Type);
                AddType(instruction.Ty2);
                if (instruction.Callee is not null)
                {
                    AddType(instruction.Callee.FnType);
                }

                foreach (var operand in instruction.Ops)
                {
                    AddType(operand.Type);
                    if (operand is LlvmConst constant && !moduleConstantSet.Contains(constant) && seen.Add(constant))
                    {
                        local.Add(constant);
                    }
                }
            }
        }

        var attributeSets = module.Functions.Where(f => f.Attrs.Length > 0).Select(f => f.Attrs).Distinct().ToList();

        var w = new BitStreamWriter();
        w.Emit('B', 8);
        w.Emit('C', 8);
        w.Emit(0xC0, 8);
        w.Emit(0xDE, 8);
        w.Enter(8, 3);
        w.Record(1, 1);

        if (attributeSets.Count > 0)
        {
            w.Enter(10, 3);
            for (var i = 0; i < attributeSets.Count; i++)
            {
                var operands = new List<ulong> { (ulong)(i + 1), 0xFFFFFFFF };
                foreach (var attribute in attributeSets[i].Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    operands.Add(0);
                    operands.Add((ulong)s_attributeIds[attribute]);
                }

                w.Record(3, operands);
            }

            w.Exit();
            w.Enter(9, 3);
            for (var i = 0; i < attributeSets.Count; i++)
            {
                w.Record(2, (ulong)(i + 1));
            }

            w.Exit();
        }

        w.Enter(17, 4);
        w.Record(1, (ulong)types.Count);
        foreach (var type in types)
        {
            switch (type.Kind)
            {
                case LlvmKind.Void:
                    w.Record(2);
                    break;
                case LlvmKind.Float:
                    w.Record(3);
                    break;
                case LlvmKind.Double:
                    w.Record(4);
                    break;
                case LlvmKind.Half:
                    w.Record(10);
                    break;
                case LlvmKind.Meta:
                    w.Record(16);
                    break;
                case LlvmKind.I1 or LlvmKind.I8 or LlvmKind.I16 or LlvmKind.I32 or LlvmKind.I64:
                    w.Record(7, (ulong)type.Bits);
                    break;
                case LlvmKind.Ptr:
                    w.Record(8, (ulong)type.Elem!.Id, 0);
                    break;
                case LlvmKind.Vector:
                    w.Record(12, (ulong)type.Count, (ulong)type.Elem!.Id);
                    break;
                case LlvmKind.Array:
                    w.Record(11, (ulong)type.Count, (ulong)type.Elem!.Id);
                    break;
                case LlvmKind.Func:
                    {
                        var operands = new List<ulong> { 0, (ulong)type.Ret!.Id };
                        operands.AddRange(type.Params.Select(p => (ulong)p.Id));
                        w.Record(21, operands);
                        break;
                    }

                case LlvmKind.Struct:
                    {
                        var operands = new List<ulong> { 0 };
                        operands.AddRange(type.Elems.Select(e => (ulong)e.Id));
                        if (type.Name is not null)
                        {
                            w.Record(19, Chars(type.Name));
                            w.Record(20, operands);
                        }
                        else
                        {
                            w.Record(18, operands);
                        }

                        break;
                    }
            }
        }

        w.Exit();

        w.Record(2, Chars(module.Triple));
        w.Record(3, Chars(module.DataLayout));
        foreach (var function in module.Functions)
        {
            var attributes = function.Attrs.Length > 0 ? attributeSets.IndexOf(function.Attrs) + 1 : 0;
            w.Record(8, (ulong)function.FnType.Id, 0, function.IsDecl ? 1UL : 0, 0, (ulong)attributes, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        }

        void WriteConstants(List<LlvmConst> list)
        {
            w.Enter(11, 4);
            LlvmType? current = null;
            foreach (var constant in list)
            {
                if (constant.Type != current)
                {
                    current = constant.Type;
                    w.Record(1, (ulong)current.Id);
                }

                switch (constant.Kind)
                {
                    case ConstKind.Null:
                        w.Record(2);
                        break;
                    case ConstKind.Undef:
                        w.Record(3);
                        break;
                    case ConstKind.Int:
                        w.Record(4, ZigZag(constant.Int));
                        break;
                    case ConstKind.Float:
                        w.Record(6, constant.Bits);
                        break;
                    case ConstKind.Data:
                        w.Record(22, constant.Data.Select(x => (ulong)x).ToArray());
                        break;
                }
            }

            w.Exit();
        }

        if (moduleConstants.Count > 0)
        {
            WriteConstants(moduleConstants);
        }

        w.Enter(15, 3);
        foreach (var md in metadata)
        {
            switch (md)
            {
                case MdString text:
                    w.Record(1, Chars(text.Text));
                    break;
                case MdValue value:
                    w.Record(2, (ulong)value.Value.Type.Id, (ulong)value.Value.Id);
                    break;
                case MdNode node:
                    w.Record(3, node.Ops.Select(o => o is null ? 0UL : (ulong)o.Id + 1).ToArray());
                    break;
            }
        }

        foreach (var (name, nodes) in module.Named)
        {
            w.Record(4, Chars(name));
            w.Record(10, nodes.Select(n => (ulong)n.Id).ToArray());
        }

        w.Exit();
        w.Enter(15, 3);
        for (var i = 0; i < s_metadataKinds.Length; i++)
        {
            var operands = new List<ulong> { (ulong)i };
            operands.AddRange(Chars(s_metadataKinds[i]));
            w.Record(6, operands);
        }

        w.Exit();

        w.Enter(14, 4);
        foreach (var function in module.Functions)
        {
            var operands = new List<ulong> { (ulong)function.Id };
            operands.AddRange(Chars(function.Name));
            w.Record(1, operands);
        }

        w.Exit();

        foreach (var function in module.Functions.Where(f => !f.IsDecl))
        {
            var next = moduleValues;
            foreach (var argument in function.Args)
            {
                argument.Id = next++;
            }

            var local = localConstants[function];
            foreach (var constant in local)
            {
                constant.Id = next++;
            }

            w.Enter(12, 4);
            w.Record(1, (ulong)function.Blocks.Count);
            if (local.Count > 0)
            {
                WriteConstants(local);
            }

            foreach (var instruction in function.Blocks.SelectMany(b => b))
            {
                ulong Rel(LlvmValue value) => (ulong)(uint)(next - value.Id);
                var operands = new List<ulong>();
                switch (instruction.Op)
                {
                    case "call":
                        operands.Add(0);
                        operands.Add(1UL << 15);
                        operands.Add((ulong)instruction.Callee!.FnType.Id);
                        operands.Add(Rel(instruction.Callee));
                        foreach (var argument in instruction.Ops)
                        {
                            operands.Add(Rel(argument));
                        }

                        w.Record(34, operands);
                        break;
                    case "ret":
                        if (instruction.Ops.Length > 0)
                        {
                            w.Record(10, Rel(instruction.Ops[0]));
                        }
                        else
                        {
                            w.Record(10);
                        }

                        break;
                    case "br":
                        if (instruction.Ops.Length == 0)
                        {
                            w.Record(11, (ulong)instruction.Blocks[0]);
                        }
                        else
                        {
                            w.Record(11, (ulong)instruction.Blocks[0], (ulong)instruction.Blocks[1], Rel(instruction.Ops[0]));
                        }

                        break;
                    case "icmp" or "fcmp":
                        operands.Add(Rel(instruction.Ops[0]));
                        operands.Add(Rel(instruction.Ops[1]));
                        operands.Add((ulong)instruction.Sub);
                        if (instruction.Flags != 0)
                        {
                            operands.Add((ulong)instruction.Flags);
                        }

                        w.Record(28, operands);
                        break;
                    case "select":
                        w.Record(29, Rel(instruction.Ops[1]), Rel(instruction.Ops[2]), Rel(instruction.Ops[0]));
                        break;
                    case "extractvalue":
                        w.Record(26, Rel(instruction.Ops[0]), (ulong)instruction.Sub);
                        break;
                    case "alloca":
                        // [allocated type, size type, size value (absolute), alignment + 1 | explicit type]
                        w.Record(19, (ulong)instruction.Ty2!.Id, (ulong)instruction.Ops[0].Type.Id, (ulong)instruction.Ops[0].Id, 3UL | (1UL << 6));
                        break;
                    case "load":
                        w.Record(20, Rel(instruction.Ops[0]), (ulong)instruction.Type.Id, 3, 0);
                        break;
                    case "store":
                        w.Record(44, Rel(instruction.Ops[0]), Rel(instruction.Ops[1]), 3, 0);
                        break;
                    case "trunc" or "zext" or "sext" or "fptoui" or "fptosi" or "uitofp" or "sitofp" or "fptrunc" or "fpext" or "bitcast":
                        w.Record(3, Rel(instruction.Ops[0]), (ulong)instruction.Ty2!.Id, (ulong)instruction.Sub);
                        break;
                    default:
                        operands.Add(Rel(instruction.Ops[0]));
                        operands.Add(Rel(instruction.Ops[1]));
                        operands.Add((ulong)instruction.Sub);
                        if (instruction.Flags != 0)
                        {
                            operands.Add((ulong)instruction.Flags);
                        }

                        w.Record(2, operands);
                        break;
                }

                if (instruction.HasValue)
                {
                    instruction.Id = next++;
                }
            }

            w.Exit();
        }

        w.Exit();
        return w.ToArray();
    }
}

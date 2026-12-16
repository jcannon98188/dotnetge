using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Shaders.Compiler.Dxil;

namespace DotNetGE.Shaders.Compiler;

internal sealed partial class DxilEmitter
{
    /// <summary>The most slot combinations a dynamic index into local memory may expand to (reads select among them, writes touch each).</summary>
    private const int MaxCombinations = 256;

    /// <summary>
    /// A location in memory. Local memory (function and private variables) is one alloca per scalar, with the position of the location as a slot
    /// offset; resource memory (storage and uniform buffers) is a byte offset into a buffer. Dynamic indexes stay symbolic until the access.
    /// </summary>
    private sealed class Place
    {
        public IrType Store = null!;
        public LlvmInst[]? Slots;
        public ResourceInfo? Resource;
        public LlvmValue? Handle;
        public int Offset;
        public List<(LlvmValue Index, int Stride, int Count)> Dynamic = [];

        public Place At(IrType store, int offset) => new()
        {
            Store = store,
            Slots = Slots,
            Resource = Resource,
            Handle = Handle,
            Offset = Offset + offset,
            Dynamic = [.. Dynamic],
        };

        public Place AtDynamic(IrType store, LlvmValue index, int stride, int count)
        {
            var place = At(store, 0);
            place.Dynamic.Add((index, stride, count));
            return place;
        }
    }

    // ---- local memory ------------------------------------------------------------------------------------------------------------

    private Place NewLocal(IrType type)
    {
        var kinds = new List<ScalarKind>();
        Kinds(type, kinds);
        var slots = kinds.Select(k => Alloca(k == ScalarKind.F32 ? _f32 : _i32)).ToArray();
        return new Place { Store = type, Slots = slots };
    }

    private LlvmValue ToSlot(LlvmValue value, ScalarKind kind) => kind == ScalarKind.Bool ? Cast("zext", value, _i32) : value;

    private LlvmValue FromSlot(LlvmValue value, ScalarKind kind) => kind == ScalarKind.Bool ? ICmp("ne", value, CI(0)) : value;

    private static int Combinations(Place place) => place.Dynamic.Aggregate(1, (total, d) => total * d.Count);

    private LlvmValue[] LoadLocal(Place place)
    {
        var kinds = new List<ScalarKind>();
        Kinds(place.Store, kinds);
        if (Combinations(place) > MaxCombinations)
        {
            throw Unsupported(default, "A dynamic index into this local array expands to too many cases for the DXIL lowering.");
        }

        LlvmValue[] At(int depth, int offset)
        {
            if (depth == place.Dynamic.Count)
            {
                var leaves = new LlvmValue[kinds.Count];
                for (var i = 0; i < kinds.Count; i++)
                {
                    leaves[i] = FromSlot(Load(place.Slots![offset + i]), kinds[i]);
                }

                return leaves;
            }

            var (index, stride, count) = place.Dynamic[depth];
            return SelectByIndex(index, count, c => At(depth + 1, offset + (c * stride)));
        }

        return At(0, place.Offset);
    }

    private void StoreLocal(Place place, LlvmValue[] values)
    {
        var kinds = new List<ScalarKind>();
        Kinds(place.Store, kinds);
        if (Combinations(place) > MaxCombinations)
        {
            throw Unsupported(default, "A dynamic index into this local array expands to too many cases for the DXIL lowering.");
        }

        void At(int depth, int offset, LlvmValue? condition)
        {
            if (depth == place.Dynamic.Count)
            {
                for (var i = 0; i < kinds.Count; i++)
                {
                    var slot = place.Slots![offset + i];
                    var value = ToSlot(values[i], kinds[i]);
                    Store(slot, condition is null ? value : Sel(condition, value, Load(slot)));
                }

                return;
            }

            var (index, stride, count) = place.Dynamic[depth];
            for (var c = 0; c < count; c++)
            {
                // An index out of range addresses the last element, as in the read.
                var match = c == count - 1 ? ICmp("uge", index, CI(count - 1)) : ICmp("eq", index, CI(c));
                At(depth + 1, offset + (c * stride), condition is null ? match : Bin("and", condition, match));
            }
        }

        At(0, place.Offset, null);
    }

    private void StoreSlots(Place place, LlvmValue[] values) => StorePlace(place, values);

    // ---- resource memory ---------------------------------------------------------------------------------------------------------

    private static int ColumnStride(MatrixType matrix) => Types.RoundUp(Types.AlignOf(matrix.ColumnType), Types.SizeOf(matrix.ColumnType));

    private static void Leaves(IrType type, int offset, List<(int Offset, ScalarKind Kind)> into)
    {
        switch (Types.Concretize(type))
        {
            case ScalarType s:
                into.Add((offset, Norm(s.Kind)));
                break;
            case VectorType v:
                for (var i = 0; i < v.Size; i++)
                {
                    into.Add((offset + (4 * i), Norm(v.Element.Kind)));
                }

                break;
            case MatrixType m:
                {
                    var stride = ColumnStride(m);
                    for (var c = 0; c < m.Columns; c++)
                    {
                        for (var r = 0; r < m.Rows; r++)
                        {
                            into.Add((offset + (c * stride) + (4 * r), Norm(m.Element.Kind)));
                        }
                    }

                    break;
                }

            case ArrayType a:
                {
                    var stride = Types.ArrayStride(a);
                    for (var i = 0; i < (a.Count ?? 0); i++)
                    {
                        Leaves(a.Element, offset + (i * stride), into);
                    }

                    break;
                }

            case StructType st:
                foreach (var member in st.Members)
                {
                    Leaves(member.Type, offset + member.Offset, into);
                }

                break;
        }
    }

    /// <summary>The byte offset of the place from its buffer, when it has dynamic indexes; <c>null</c> when it is static.</summary>
    private LlvmValue? DynamicBytes(Place place)
    {
        LlvmValue? total = null;
        foreach (var (index, stride, _) in place.Dynamic)
        {
            var scaled = stride == 1 ? index : Bin("mul", index, CI(stride));
            total = total is null ? scaled : Bin("add", total, scaled);
        }

        return total;
    }

    private LlvmValue[] LoadResource(Place place)
    {
        var leaves = new List<(int Offset, ScalarKind Kind)>();
        Leaves(place.Store, place.Offset, leaves);
        var dynamic = DynamicBytes(place);
        var result = new LlvmValue[leaves.Count];
        if (place.Resource!.Class == 2)
        {
            var rows = new Dictionary<(int Row, bool Float), LlvmValue>();
            for (var i = 0; i < leaves.Count; i++)
            {
                var (offset, kind) = leaves[i];
                var isFloat = kind == ScalarKind.F32;
                if (!rows.TryGetValue((offset / 16, isFloat), out var row))
                {
                    var index = dynamic is null ? (LlvmValue)CI(offset / 16) : Bin("add", Bin("lshr", dynamic, CI(4)), CI(offset / 16));
                    row = DxOp("cbufferLoadLegacy", isFloat ? "f32" : "i32", CBufRet(kind), Reads, 59, place.Handle!, index);
                    rows[(offset / 16, isFloat)] = row;
                }

                result[i] = ExtractValue(row, (offset % 16) / 4, Machine(isFloat ? ScalarKind.F32 : ScalarKind.I32));
            }

            return result;
        }

        var start = 0;
        while (start < leaves.Count)
        {
            var end = start + 1;
            while (end < leaves.Count && end - start < 4 && leaves[end].Offset == leaves[end - 1].Offset + 4)
            {
                end++;
            }

            var offset = dynamic is null ? (LlvmValue)CI(leaves[start].Offset) : Bin("add", dynamic, CI(leaves[start].Offset));
            var loaded = DxOp("bufferLoad", "i32", ResRet(ScalarKind.I32), Reads, 68, place.Handle!, offset, UndefI32);
            for (var i = start; i < end; i++)
            {
                var word = ExtractValue(loaded, i - start, _i32);
                result[i] = leaves[i].Kind == ScalarKind.F32 ? Cast("bitcast", word, _f32) : word;
            }

            start = end;
        }

        return result;
    }

    private void StoreResource(Place place, LlvmValue[] values)
    {
        var leaves = new List<(int Offset, ScalarKind Kind)>();
        Leaves(place.Store, place.Offset, leaves);
        var dynamic = DynamicBytes(place);
        var start = 0;
        while (start < leaves.Count)
        {
            var end = start + 1;
            while (end < leaves.Count && end - start < 4 && leaves[end].Offset == leaves[end - 1].Offset + 4)
            {
                end++;
            }

            var offset = dynamic is null ? (LlvmValue)CI(leaves[start].Offset) : Bin("add", dynamic, CI(leaves[start].Offset));
            var arguments = new List<LlvmValue> { place.Handle!, offset, UndefI32 };
            for (var i = 0; i < 4; i++)
            {
                if (start + i < end)
                {
                    var value = values[start + i];
                    arguments.Add(leaves[start + i].Kind == ScalarKind.F32 ? Cast("bitcast", value, _i32) : value);
                }
                else
                {
                    arguments.Add(UndefI32);
                }
            }

            arguments.Add(C8((1 << (end - start)) - 1));
            DxOp("bufferStore", "i32", _void, Effect, 69, [.. arguments]);
            start = end;
        }
    }

    // ---- places ------------------------------------------------------------------------------------------------------------------

    private LlvmValue[] LoadPlace(Place place) => place.Resource is null ? LoadLocal(place) : LoadResource(place);

    private void StorePlace(Place place, LlvmValue[] values)
    {
        if (place.Resource is null)
        {
            StoreLocal(place, values);
        }
        else
        {
            StoreResource(place, values);
        }
    }

    private Place GlobalPlace(IrVariable variable)
    {
        if (_places.TryGetValue(variable, out var existing))
        {
            return existing;
        }

        if (_handles.TryGetValue(variable, out var handle) && variable.Space is AddressSpace.Uniform or AddressSpace.Storage)
        {
            var place = new Place { Store = variable.Type, Resource = handle.Info, Handle = handle.Handle };
            _places[variable] = place;
            return place;
        }

        throw Unsupported(variable.Span, $"The variable '{variable.Name}' has no DXIL lowering.");
    }

    private Place RefPlace(IrExpr expression)
    {
        switch (expression)
        {
            case IrVariableRef { Variable: var variable }:
                if (variable.Kind == VariableKind.GlobalVar)
                {
                    return GlobalPlace(variable);
                }

                if (_places.TryGetValue(variable, out var local))
                {
                    return local;
                }

                break;
            case IrIndex index:
                return Element(RefPlace(index.Target), index.Index, index.Span);
            case IrMember member:
                {
                    var parent = RefPlace(member.Target);
                    var structure = (StructType)Types.Concretize(parent.Store);
                    var delta = parent.Resource is null
                        ? structure.Members.Take(member.Member.Index).Sum(m => Count(m.Type))
                        : member.Member.Offset;
                    return parent.At(member.Member.Type, delta);
                }

            case IrSwizzle { Components.Count: 1 } swizzle:
                {
                    var parent = RefPlace(swizzle.Target);
                    var vector = (VectorType)Types.Concretize(parent.Store);
                    return parent.At(vector.Element, parent.Resource is null ? swizzle.Components[0] : 4 * swizzle.Components[0]);
                }

            case IrDeref deref:
                return PointerPlace(deref.Pointer);
        }

        throw Unsupported(expression.Span, "This memory reference has no DXIL lowering.");
    }

    private Place PointerPlace(IrExpr pointer)
    {
        switch (pointer)
        {
            case IrAddressOf addressOf:
                return RefPlace(addressOf.Reference);
            case IrVariableRef { Variable: var variable } when _places.TryGetValue(variable, out var place):
                return place;
            case IrDeref deref:
                return PointerPlace(deref.Pointer);
        }

        throw Unsupported(pointer.Span, "This pointer expression has no DXIL lowering.");
    }

    private Place Element(Place parent, IrExpr indexExpression, SourceSpan span)
    {
        var (count, element, slots, bytes) = Types.Concretize(parent.Store) switch
        {
            VectorType v => ((int?)v.Size, (IrType)v.Element, 1, 4),
            MatrixType m => (m.Columns, m.ColumnType, m.Rows, ColumnStride(m)),
            ArrayType a => (a.Count, a.Element, Count(a.Element), Types.ArrayStride(a)),
            _ => throw Unsupported(span, "This index has no DXIL lowering."),
        };

        var stride = parent.Resource is null ? slots : bytes;
        if (indexExpression.Constant is { IsOpaque: false } constant)
        {
            var n = (int)AsLong(constant);
            return parent.At(element, n * stride);
        }

        var index = Eval(indexExpression)[0];
        if (parent.Resource is null)
        {
            return parent.AtDynamic(element, index, stride, count ?? 1);
        }

        if (parent.Resource.Class == 2 && stride % 16 != 0)
        {
            throw Unsupported(span, "A dynamic index into a uniform buffer needs elements that are a multiple of 16 bytes apart.");
        }

        if (count is { } size)
        {
            // An index out of range addresses the last element, never memory outside the array.
            index = Sel(ICmp("ult", index, CI(size)), index, CI(size - 1));
        }

        return parent.AtDynamic(element, index, stride, 0);
    }
}

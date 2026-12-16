using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Shaders.Compiler.Dxil;

namespace DotNetGE.Shaders.Compiler;

internal sealed partial class DxilEmitter
{
    private readonly Dictionary<IrVariable, LlvmValue[]> _values = [];
    private readonly Dictionary<IrVariable, Place> _places = [];
    private readonly Dictionary<IrVariable, ResourceInfo> _resourceOf = [];
    private readonly Dictionary<IrVariable, (ResourceInfo Info, LlvmValue Handle)> _handles = [];
    private readonly Dictionary<IrIoVariable, SigElement> _inputElements = [];
    private readonly Dictionary<IrIoVariable, SigElement> _outputElements = [];
    private ResourceInfo? _firstInstance;
    private LlvmValue? _firstInstanceHandle;

    /// <summary>The register space of the constant buffer that carries a draw's first instance (see <see cref="DeclareFirstInstance"/>); the Direct3D 12 Backend's root signature declares the same space.</summary>
    public const int FirstInstanceSpace = 4000;

    // ---- resources ---------------------------------------------------------------------------------------------------------------

    private static int ComponentOf(ScalarKind kind) => kind switch
    {
        ScalarKind.F32 => 9,
        ScalarKind.U32 => 5,
        _ => 4,
    };

    private static int FormatComponent(string? format) => format switch
    {
        null => 9,
        _ when format.EndsWith("unorm", StringComparison.Ordinal) || format.Contains("unorm", StringComparison.Ordinal) => 14,
        _ when format.Contains("snorm", StringComparison.Ordinal) => 13,
        _ when format.Contains("uint", StringComparison.Ordinal) => 5,
        _ when format.Contains("sint", StringComparison.Ordinal) => 4,
        _ => 9,
    };

    private static int TextureKindCode(TextureType texture) => texture.Kind switch
    {
        TextureKind.Multisampled or TextureKind.DepthMultisampled => 3,
        _ => texture.Dimension switch
        {
            TextureDimension.D1 => 1,
            TextureDimension.D2 => 2,
            TextureDimension.D2Array => 7,
            TextureDimension.D3 => 4,
            TextureDimension.Cube => 5,
            _ => 9,
        },
    };

    private void BuildResources(ShaderInfo info, List<IrVariable> globals)
    {
        var next = new int[4];
        foreach (var variable in globals)
        {
            if (Types.ContainsF16(variable.Type))
            {
                throw Fail(Diagnostics.UnsupportedType, variable.Span, "f16 has no DXIL lowering in V1 (shader-f16 is no Feature).");
            }

            ResourceInfo? resource = null;
            switch (variable.Space)
            {
                case AddressSpace.Uniform:
                    resource = new ResourceInfo
                    {
                        Class = 2,
                        Type = _m.Types.Struct("struct." + variable.Name, _i32),
                        CbufferBytes = Types.RoundUp(16, Types.SizeOf(variable.Type)),
                    };
                    break;
                case AddressSpace.Storage:
                    if (Types.ContainsAtomic(variable.Type))
                    {
                        throw Unsupported(variable.Span, "Atomics have no DXIL lowering in V1.");
                    }

                    resource = variable.Access == AccessMode.Read
                        ? new ResourceInfo { Class = 0, Kind = 11, Type = _m.Types.Struct("struct.ByteAddressBuffer", _i32) }
                        : new ResourceInfo { Class = 1, Kind = 11, Type = _m.Types.Struct("struct.RWByteAddressBuffer", _i32) };
                    break;
                case AddressSpace.Handle:
                    resource = TextureOrSampler(variable);
                    break;
                case AddressSpace.Workgroup:
                    throw Unsupported(variable.Span, "Workgroup memory and barriers have no DXIL lowering in V1.");
            }

            if (resource is null)
            {
                continue;
            }

            resource.RangeId = next[resource.Class]++;
            resource.Space = variable.Group ?? 0;
            resource.LowerBound = variable.Binding ?? 0;
            _resourceOf[variable] = resource;
            info.Resources.Add(resource);
        }
    }

    private ResourceInfo TextureOrSampler(IrVariable variable)
    {
        switch (variable.Type)
        {
            case SamplerType sampler:
                return new ResourceInfo
                {
                    Class = 3,
                    Kind = sampler.Comparison ? 1 : 0,
                    Type = _m.Types.Struct(sampler.Comparison ? "struct.SamplerComparisonState" : "struct.SamplerState", _i32),
                };
            case TextureType { Kind: TextureKind.External }:
                throw Unsupported(variable.Span, "texture_external has no DXIL lowering in V1.");
            case TextureType { Kind: TextureKind.Storage } storage:
                return new ResourceInfo
                {
                    Class = 1,
                    Kind = TextureKindCode(storage),
                    ComponentType = FormatComponent(storage.Format),
                    Type = _m.Types.Struct("class.RWTexture", _i32),
                };
            case TextureType texture:
                return new ResourceInfo
                {
                    Class = 0,
                    Kind = TextureKindCode(texture),
                    ComponentType = texture.Kind is TextureKind.Depth or TextureKind.DepthMultisampled ? 9 : ComponentOf(Norm(texture.SampledType!.Kind)),
                    Type = _m.Types.Struct("class.Texture", _i32),
                };
            default:
                throw Unsupported(variable.Span, "This resource has no DXIL lowering.");
        }
    }

    /// <summary>Creates the handle of every used resource at the start of the entry block.</summary>
    private void CreateHandles()
    {
        foreach (var (variable, resource) in _resourceOf)
        {
            var handle = DxOp("createHandle", string.Empty, _handleType, Reads, 57, C8(resource.Class), CI(resource.RangeId), CI(resource.LowerBound), CB(false));
            _handles[variable] = (resource, handle);
        }

        if (_firstInstance is { } first)
        {
            _firstInstanceHandle = DxOp("createHandle", string.Empty, _handleType, Reads, 57, C8(first.Class), CI(first.RangeId), CI(first.LowerBound), CB(false));
        }
    }

    /// <summary>
    /// WebGPU's <c>instance_index</c> counts from the draw's first instance, while Direct3D's <c>SV_InstanceID</c> always starts at 0. A vertex entry point that reads <c>instance_index</c> therefore declares a constant
    /// buffer of one value in register b0 of <see cref="FirstInstanceSpace"/>, which the Direct3D 12 Backend binds as a root constant and sets before every draw, and adds it to <c>SV_InstanceID</c>.
    /// </summary>
    private void DeclareFirstInstance(ShaderInfo info)
    {
        if (_entry.Stage != ShaderStage.Vertex || !_entry.Inputs.Any(i => i.Builtin == "instance_index"))
        {
            return;
        }

        _firstInstance = new ResourceInfo
        {
            Class = 2,
            Type = _m.Types.Struct("struct.FirstInstance", _i32),
            CbufferBytes = 16,
            RangeId = info.Resources.Count(r => r.Class == 2),
            Space = FirstInstanceSpace,
            LowerBound = 0,
            Name = "FirstInstance",
        };
        info.Resources.Add(_firstInstance);
    }

    private (ResourceInfo Info, LlvmValue Handle) HandleOf(IrExpr expression)
    {
        while (expression is IrLoad load)
        {
            expression = load.Reference;
        }

        if (expression is IrVariableRef { Variable: var variable } && _handles.TryGetValue(variable, out var handle))
        {
            return handle;
        }

        throw Unsupported(expression.Span, "This texture or sampler expression has no DXIL lowering.");
    }

    // ---- signature ---------------------------------------------------------------------------------------------------------------

    private static int InterpolationOf(IrIoVariable io)
    {
        var element = Types.ElementOf(Types.Concretize(io.Type))!.Kind;
        if (element != ScalarKind.F32)
        {
            return 1;
        }

        var parts = (io.Interpolation ?? "perspective,center").Split(',');
        var sampling = parts.Length > 1 ? parts[1].Trim() : "center";
        return parts[0].Trim() switch
        {
            "flat" => 1,
            "linear" => sampling switch { "centroid" => 5, "sample" => 7, _ => 4 },
            _ => sampling switch { "centroid" => 3, "sample" => 6, _ => 2 },
        };
    }

    private SigElement Element(IrIoVariable io, bool input)
    {
        var type = Types.Concretize(io.Type);
        var kind = Types.ElementOf(type)!.Kind;
        var element = new SigElement
        {
            Component = ComponentOf(Norm(kind)),
            Cols = type is VectorType v ? v.Size : 1,
        };

        switch (io.Builtin)
        {
            case null:
                if (!input && _entry.Stage == ShaderStage.Fragment)
                {
                    element.Name = "SV_Target";
                    element.Kind = 16;
                }
                else
                {
                    element.Name = "TEXCOORD";
                    element.Kind = 0;
                    element.Interpolation = _entry.Stage == ShaderStage.Vertex && input ? 0 : InterpolationOf(io);
                }

                element.Index = io.Location ?? 0;
                break;
            case "position":
                element.Name = "SV_Position";
                element.Kind = 3;
                element.Interpolation = 4;
                break;
            case "vertex_index":
                element.Name = "SV_VertexID";
                element.Kind = 1;
                break;
            case "instance_index":
                element.Name = "SV_InstanceID";
                element.Kind = 2;
                break;
            case "front_facing":
                element.Name = "SV_IsFrontFace";
                element.Kind = 13;
                element.Component = 5;
                element.Interpolation = 1;
                break;
            case "frag_depth":
                element.Name = "SV_Depth";
                element.Kind = 17;
                break;
            default:
                throw Fail(Diagnostics.UnsupportedBuiltin, _entry.Function.Span, $"The built-in value '{io.Builtin}' has no DXIL lowering in V1.");
        }

        return element;
    }

    private void BuildSignature(ShaderInfo info)
    {
        if (_entry.Stage == ShaderStage.Compute)
        {
            return;
        }

        foreach (var io in _entry.Inputs)
        {
            var element = Element(io, input: true);
            element.Id = info.Inputs.Count;
            info.Inputs.Add(element);
            _inputElements[io] = element;
        }

        foreach (var io in _entry.Outputs)
        {
            var element = Element(io, input: false);
            element.Id = info.Outputs.Count;
            info.Outputs.Add(element);
            _outputElements[io] = element;
        }

        // Register allocation. Vertex inputs take one register each by location; vertex outputs and fragment inputs put the position in the first
        // register and the user locations after it, by location; the system values with no register stay unallocated.
        if (_entry.Stage == ShaderStage.Vertex)
        {
            // Vertex inputs, system values included, take one register each in declaration order.
            for (var row = 0; row < info.Inputs.Count; row++)
            {
                info.Inputs[row].StartRow = row;
            }

            Allocate(info.Outputs, firstRow: 0, positionFirst: true);
        }
        else
        {
            // The vertex shader always writes the position to its first output register, and Direct3D 12 links a fragment input to the vertex output of the same register, so a fragment shader with varyings that
            // does not read the position still has it in its input signature, unused and first, as if the shader had declared it: its varyings then start at the second register, as the vertex shader's do.
            if (info.Inputs.Any(e => e.Kind == 0) && !info.Inputs.Any(e => e.Kind == 3))
            {
                info.Inputs.Insert(0, new SigElement { Name = "SV_Position", Kind = 3, Interpolation = 4, Component = ComponentOf(Norm(ScalarKind.F32)), Cols = 4 });
                for (var id = 0; id < info.Inputs.Count; id++)
                {
                    info.Inputs[id].Id = id;
                }
            }

            Allocate(info.Inputs, firstRow: 0, positionFirst: true);
            foreach (var element in info.Outputs)
            {
                element.StartRow = element.Kind == 16 ? element.Index : -1;
                element.StartCol = 0;
            }
        }
    }

    private static void Allocate(List<SigElement> elements, int firstRow, bool positionFirst)
    {
        // Registers are packed the way DXC packs them: the position takes a register of its own, and every other element goes into the first
        // register that has enough free contiguous components and the same interpolation mode.
        var rows = new List<(int Mask, int Interpolation)>();
        var row = firstRow;
        foreach (var position in elements.Where(e => e.Kind == 3))
        {
            position.StartRow = row++;
            position.StartCol = 0;
        }

        // The user elements go first and the front-face flag after them, as DXC allocates: a system value that is only a fragment input must not move the registers of the varyings, which have to match the
        // vertex shader's outputs register for register, and the vertex shader has no such value.
        foreach (var element in elements.Where(e => e.Kind == 0).Concat(elements.Where(e => e.Kind == 13)))
        {
            var width = (1 << element.Cols) - 1;
            var placed = false;
            for (var r = 0; r < rows.Count && !placed; r++)
            {
                if (rows[r].Interpolation != element.Interpolation)
                {
                    continue;
                }

                for (var col = 0; col + element.Cols <= 4; col++)
                {
                    if ((rows[r].Mask & (width << col)) == 0)
                    {
                        rows[r] = (rows[r].Mask | (width << col), rows[r].Interpolation);
                        element.StartRow = row + r;
                        element.StartCol = col;
                        placed = true;
                        break;
                    }
                }
            }

            if (!placed)
            {
                rows.Add((width, element.Interpolation));
                element.StartRow = row + rows.Count - 1;
                element.StartCol = 0;
            }
        }

        foreach (var other in elements.Where(e => !e.Allocated))
        {
            other.StartRow = -1;
        }
    }

    // ---- inputs and outputs ------------------------------------------------------------------------------------------------------

    private LlvmValue[][] LoadEntryInputs(IrFunction function)
    {
        var arguments = new List<LlvmValue[]>();
        var index = 0;
        foreach (var parameter in function.Parameters)
        {
            if (Types.Concretize(parameter.Type) is StructType structure)
            {
                var values = new List<LlvmValue>();
                foreach (var _ in structure.Members)
                {
                    values.AddRange(LoadInput(_entry.Inputs[index++]));
                }

                arguments.Add([.. values]);
            }
            else
            {
                arguments.Add(LoadInput(_entry.Inputs[index++]));
            }
        }

        return [.. arguments];
    }

    private LlvmValue[] LoadInput(IrIoVariable io)
    {
        if (_entry.Stage == ShaderStage.Compute)
        {
            var (opcode, name, components) = io.Builtin switch
            {
                "global_invocation_id" => (93, "threadId", 3),
                "local_invocation_id" => (95, "threadIdInGroup", 3),
                "workgroup_id" => (94, "groupId", 3),
                "local_invocation_index" => (96, "flattenedThreadIdInGroup", 0),
                _ => throw Fail(Diagnostics.UnsupportedBuiltin, _entry.Function.Span, $"The built-in value '{io.Builtin}' has no DXIL lowering in V1."),
            };
            if (components == 0)
            {
                return [DxOp(name, "i32", _i32, Pure, opcode)];
            }

            return [.. Enumerable.Range(0, components).Select(c => (LlvmValue)DxOp(name, "i32", _i32, Pure, opcode, CI(c)))];
        }

        var element = _inputElements[io];
        var kind = KindOf(io.Type);
        var machine = kind == ScalarKind.F32 ? ScalarKind.F32 : ScalarKind.I32;
        var loaded = new List<LlvmValue>();
        for (var c = 0; c < element.Cols; c++)
        {
            LlvmValue value = DxOp("loadInput", Overload(machine), Machine(machine), Pure, 4, CI(element.Id), CI(0), C8(c), UndefI32);
            if (io.Builtin == "instance_index" && _firstInstanceHandle is { } firstHandle)
            {
                var row = DxOp("cbufferLoadLegacy", "i32", CBufRet(ScalarKind.U32), Reads, 59, firstHandle, CI(0));
                value = Bin("add", value, ExtractValue(row, 0, _i32));
            }

            loaded.Add(kind == ScalarKind.Bool ? ICmp("ne", value, CI(0)) : value);
        }

        return [.. loaded];
    }

    private void StoreOutputs(ShaderInfo info, LlvmValue[] result)
    {
        var function = _entry.Function;
        if (function.ReturnType is VoidType)
        {
            return;
        }

        if (Types.Concretize(function.ReturnType) is StructType structure)
        {
            var offset = 0;
            var index = 0;
            foreach (var member in structure.Members)
            {
                var count = Count(member.Type);
                StoreOutput(_entry.Outputs[index++], result.Skip(offset).Take(count).ToArray());
                offset += count;
            }
        }
        else
        {
            StoreOutput(_entry.Outputs[0], result);
        }
    }

    private void StoreOutput(IrIoVariable io, LlvmValue[] values)
    {
        var element = _outputElements[io];
        var kind = KindOf(io.Type);
        var machine = kind == ScalarKind.F32 ? ScalarKind.F32 : ScalarKind.I32;
        for (var c = 0; c < element.Cols; c++)
        {
            DxOp("storeOutput", Overload(machine), _void, Effect, 5, CI(element.Id), CI(0), C8(c), values[c]);
        }
    }

    private void InitializePrivates(List<IrVariable> globals)
    {
        foreach (var variable in globals.Where(g => g.Space == AddressSpace.Private))
        {
            var place = NewLocal(variable.Type);
            _places[variable] = place;
            StoreSlots(place, variable.Initializer is { } initializer ? Eval(initializer) : Zero(variable.Type));
        }
    }
}

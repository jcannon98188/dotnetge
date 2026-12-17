using System;
using System.Linq;
using DotNetGE.Bindings.D3D12;
using Dev = DotNetGE.Bindings.D3D12.Device;

namespace DotNetGE.Rhi.D3D12;

public sealed unsafe partial class D3D12Backend
{
    private byte[] Container(ProgrammableStage stage)
    {
        var shader = Get(_shaders, stage.Module.Value, "ShaderModule");
        return shader.Entries.TryGetValue(stage.EntryPoint, out var container)
            ? container
            : throw new InvalidOperationException($"The shader module has no entry point '{stage.EntryPoint}'. It has: {string.Join(", ", shader.Entries.Keys.Select(k => "'" + k + "'"))}.");
    }

    /// <inheritdoc />
    public void CreateRenderPipeline(RenderPipelineHandle handle, RenderPipelineDescriptor descriptor)
    {
        _cx.ThrowIfLost();
        var layout = Get(_pipelineLayouts, descriptor.Layout.Value, "PipelineLayout");
        var vertex = Container(descriptor.Vertex);
        var fragment = descriptor.Fragment is { } stage ? Container(stage) : [];

        var elements = descriptor.VertexBuffers
            .SelectMany((buffer, slot) => buffer.Attributes.Select(a => new InputElementDesc
            {
                SemanticIndex = a.ShaderLocation,
                Format = D3D12Mapping.Vertex(a.Format),
                InputSlot = (uint)slot,
                AlignedByteOffset = (uint)a.Offset,
                InputSlotClass = InputClassification.PerVertexData,
            }))
            .ToArray();

        var blend = new BlendDesc();
        for (var i = 0; i < 8; i++)
        {
            blend.RenderTarget[i] = D3D12Mapping.BlendTarget(descriptor.Blend);
        }

        var hasDepth = descriptor.DepthFormat != TextureFormat.Undefined;
        var keep = new DepthStencilOpDesc { StencilFailOp = StencilOp.Keep, StencilDepthFailOp = StencilOp.Keep, StencilPassOp = StencilOp.Keep, StencilFunc = ComparisonFunc.Always };
        void* state = null;
        fixed (byte* pVertex = vertex)
        fixed (byte* pFragment = fragment)
        fixed (byte* semantic = "TEXCOORD\0"u8)
        fixed (InputElementDesc* pElements = elements)
        {
            for (var i = 0; i < elements.Length; i++)
            {
                pElements[i].SemanticName = semantic;
            }

            var desc = new GraphicsPipelineStateDesc
            {
                RootSignature = layout.RootSignature,
                VS = new ShaderBytecode { Code = pVertex, Length = (nuint)vertex.Length },
                PS = new ShaderBytecode { Code = pFragment, Length = (nuint)fragment.Length },
                BlendState = blend,
                SampleMask = 0xFFFFFFFF,
                // Direct3D's clip space has +Y up, as WebGPU's does, so its counterclockwise winding is the RHI's.
                RasterizerState = new RasterizerDesc
                {
                    FillMode = FillMode.Solid,
                    CullMode = D3D12Mapping.Cull(descriptor.CullMode),
                    FrontCounterClockwise = descriptor.FrontFace == FrontFace.CounterClockwise ? 1 : 0,
                    DepthBias = hasDepth ? descriptor.DepthBias.Constant : 0,
                    DepthBiasClamp = hasDepth ? descriptor.DepthBias.Clamp : 0f,
                    SlopeScaledDepthBias = hasDepth ? descriptor.DepthBias.SlopeScale : 0f,
                    DepthClipEnable = 1,
                },
                DepthStencilState = new DepthStencilDesc
                {
                    DepthEnable = hasDepth ? 1 : 0,
                    DepthWriteMask = hasDepth && descriptor.DepthWriteEnabled ? DepthWriteMask.All : DepthWriteMask.Zero,
                    DepthFunc = ComparisonFunc.Less,
                    FrontFace = keep,
                    BackFace = keep,
                },
                InputLayout = new InputLayoutDesc { InputElementDescs = elements.Length == 0 ? null : pElements, NumElements = (uint)elements.Length },
                PrimitiveTopologyType = D3D12Mapping.TopologyType(descriptor.Topology),
                NumRenderTargets = (uint)descriptor.ColorFormats.Count,
                DSVFormat = hasDepth ? Format.D32Float : Format.Unknown,
                SampleDesc = new SampleDesc { Count = 1 },
            };
            for (var i = 0; i < descriptor.ColorFormats.Count; i++)
            {
                desc.RTVFormats[i] = D3D12Mapping.ResourceFormat(descriptor.ColorFormats[i], sampledDepth: false);
            }

            var iid = Iid.PipelineState;
            _cx.Check(Dev.CreateGraphicsPipelineState(_cx.Device, &desc, &iid, &state), "CreateRenderPipeline");
        }

        _renderPipelines[handle.Value] = new PipelineEntry
        {
            State = state,
            Layout = layout,
            Topology = D3D12Mapping.Topology(descriptor.Topology),
            VertexStrides = [.. descriptor.VertexBuffers.Select(b => (uint)b.ArrayStride)],
        };
    }

    /// <inheritdoc />
    public void DestroyRenderPipeline(RenderPipelineHandle handle)
    {
        if (_renderPipelines.TryRemove(handle.Value, out var entry))
        {
            Com.Release(entry.State);
        }
    }

    /// <inheritdoc />
    public void CreateComputePipeline(ComputePipelineHandle handle, ComputePipelineDescriptor descriptor)
    {
        _cx.ThrowIfLost();
        var layout = Get(_pipelineLayouts, descriptor.Layout.Value, "PipelineLayout");
        var compute = Container(descriptor.Compute);
        void* state = null;
        fixed (byte* pCompute = compute)
        {
            var desc = new ComputePipelineStateDesc
            {
                RootSignature = layout.RootSignature,
                CS = new ShaderBytecode { Code = pCompute, Length = (nuint)compute.Length },
            };
            var iid = Iid.PipelineState;
            _cx.Check(Dev.CreateComputePipelineState(_cx.Device, &desc, &iid, &state), "CreateComputePipeline");
        }

        _computePipelines[handle.Value] = new PipelineEntry { State = state, Layout = layout, IsCompute = true };
    }

    /// <inheritdoc />
    public void DestroyComputePipeline(ComputePipelineHandle handle)
    {
        if (_computePipelines.TryRemove(handle.Value, out var entry))
        {
            Com.Release(entry.State);
        }
    }

    /// <inheritdoc />
    public bool IsPipelineReady(RenderPipelineHandle handle) => _renderPipelines.ContainsKey(handle.Value);

    /// <inheritdoc />
    public bool IsPipelineReady(ComputePipelineHandle handle) => _computePipelines.ContainsKey(handle.Value);
}

/// <summary>
/// The policy ADR 0009 sets for the Windows default Backend. Direct3D 12 becomes the default only once the full managed DXIL backend passes the DXC validator on Windows and
/// Linux CI, matches <c>dxc</c> on the derived parts, and runs identically on hardware and WARP. Until those gates pass in CI the default stays Vulkan; this flag is the one
/// place that changes when they do, and a Case holds it to Vulkan until then.
/// </summary>
public static class D3D12Policy
{
    /// <summary>Whether Direct3D 12 is the Windows default Backend. It is not: the DXIL gates have not passed in CI yet.</summary>
    public const bool IsWindowsDefaultBackend = false;
}

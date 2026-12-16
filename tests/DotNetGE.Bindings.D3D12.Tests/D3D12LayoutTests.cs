using System;
using System.Runtime.CompilerServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Bindings.D3D12.Tests;

/// <summary>
/// Every struct the Backend passes to or reads from Direct3D 12 has the size and field offsets the Windows SDK headers give it on x64. The numbers are the C layouts
/// (sizeof and offsetof as the headers compile); a wrong one is a crash or a silently wrong call in the Backend, so they are pinned here.
/// </summary>
[TestClass]
public sealed unsafe class D3D12LayoutTests
{
    private static int Offset(void* container, void* field) => (int)((byte*)field - (byte*)container);

    [TestMethod]
    public void Handles_and_small_structs_have_the_header_sizes()
    {
        Assert.AreEqual(8, Unsafe.SizeOf<CpuDescriptorHandle>());
        Assert.AreEqual(8, Unsafe.SizeOf<GpuDescriptorHandle>());
        Assert.AreEqual(8, Unsafe.SizeOf<Luid>());
        Assert.AreEqual(16, Unsafe.SizeOf<CommandQueueDesc>());
        Assert.AreEqual(48, Unsafe.SizeOf<SwapChainDesc1>());
        Assert.AreEqual(16, Unsafe.SizeOf<DescriptorHeapDesc>());
        Assert.AreEqual(20, Unsafe.SizeOf<HeapProperties>());
        Assert.AreEqual(16, Unsafe.SizeOf<Range>());
        Assert.AreEqual(24, Unsafe.SizeOf<Box>());
        Assert.AreEqual(16, Unsafe.SizeOf<Rect>());
        Assert.AreEqual(24, Unsafe.SizeOf<Viewport>());
        Assert.AreEqual(16, Unsafe.SizeOf<VertexBufferView>());
        Assert.AreEqual(16, Unsafe.SizeOf<IndexBufferView>());
        Assert.AreEqual(16, Unsafe.SizeOf<ConstantBufferViewDesc>());
        Assert.AreEqual(52, Unsafe.SizeOf<SamplerDesc>());
        Assert.AreEqual(20, Unsafe.SizeOf<DescriptorRange>());
        Assert.AreEqual(20, Unsafe.SizeOf<ClearValue>());
        Assert.AreEqual(8, Unsafe.SizeOf<SampleDesc>());
    }

    [TestMethod]
    public void FeatureDataD3D12Options_matches_D3D12_FEATURE_DATA_D3D12_OPTIONS()
    {
        var data = default(FeatureDataD3D12Options);

        Assert.AreEqual(60, Unsafe.SizeOf<FeatureDataD3D12Options>());
        Assert.AreEqual(16, Offset(&data, &data.ResourceBindingTier));
        Assert.AreEqual(56, Offset(&data, &data.ResourceHeapTier));
    }

    [TestMethod]
    public void AdapterDesc1_matches_DXGI_ADAPTER_DESC1()
    {
        var desc = default(AdapterDesc1);

        Assert.AreEqual(312, Unsafe.SizeOf<AdapterDesc1>());
        Assert.AreEqual(256, Offset(&desc, &desc.VendorId));
        Assert.AreEqual(260, Offset(&desc, &desc.DeviceId));
        Assert.AreEqual(264, Offset(&desc, &desc.SubSysId));
        Assert.AreEqual(268, Offset(&desc, &desc.Revision));
        Assert.AreEqual(272, Offset(&desc, &desc.DedicatedVideoMemory));
        Assert.AreEqual(280, Offset(&desc, &desc.DedicatedSystemMemory));
        Assert.AreEqual(288, Offset(&desc, &desc.SharedSystemMemory));
        Assert.AreEqual(296, Offset(&desc, &desc.AdapterLuid));
        Assert.AreEqual(304, Offset(&desc, &desc.Flags));
    }

    [TestMethod]
    public void ResourceDesc_matches_D3D12_RESOURCE_DESC()
    {
        var desc = default(ResourceDesc);

        Assert.AreEqual(56, Unsafe.SizeOf<ResourceDesc>());
        Assert.AreEqual(8, Offset(&desc, &desc.Alignment));
        Assert.AreEqual(16, Offset(&desc, &desc.Width));
        Assert.AreEqual(24, Offset(&desc, &desc.Height));
        Assert.AreEqual(28, Offset(&desc, &desc.DepthOrArraySize));
        Assert.AreEqual(30, Offset(&desc, &desc.MipLevels));
        Assert.AreEqual(32, Offset(&desc, &desc.Format));
        Assert.AreEqual(36, Offset(&desc, &desc.SampleCount));
        Assert.AreEqual(40, Offset(&desc, &desc.SampleQuality));
        Assert.AreEqual(44, Offset(&desc, &desc.Layout));
        Assert.AreEqual(48, Offset(&desc, &desc.Flags));
    }

    [TestMethod]
    public void ResourceBarrier_and_the_copy_locations_match_their_headers()
    {
        var barrier = default(ResourceBarrier);
        Assert.AreEqual(32, Unsafe.SizeOf<ResourceBarrier>());
        Assert.AreEqual(8, Offset(&barrier, &barrier.Resource));
        Assert.AreEqual(16, Offset(&barrier, &barrier.Subresource));
        Assert.AreEqual(20, Offset(&barrier, &barrier.StateBefore));
        Assert.AreEqual(24, Offset(&barrier, &barrier.StateAfter));

        var location = default(TextureCopyLocation);
        Assert.AreEqual(48, Unsafe.SizeOf<TextureCopyLocation>());
        Assert.AreEqual(8, Offset(&location, &location.Type));
        Assert.AreEqual(16, Offset(&location, &location.PlacedFootprint));
        Assert.AreEqual(16, Offset(&location, &location.SubresourceIndex));
        Assert.AreEqual(20, Unsafe.SizeOf<SubresourceFootprint>());
        Assert.AreEqual(32, Unsafe.SizeOf<PlacedSubresourceFootprint>());
    }

    [TestMethod]
    public void The_view_descriptions_match_their_headers()
    {
        Assert.AreEqual(40, Unsafe.SizeOf<ShaderResourceViewDesc>());
        Assert.AreEqual(40, Unsafe.SizeOf<UnorderedAccessViewDesc>());
        Assert.AreEqual(24, Unsafe.SizeOf<RenderTargetViewDesc>());
        Assert.AreEqual(24, Unsafe.SizeOf<DepthStencilViewDesc>());
        Assert.AreEqual(24, Unsafe.SizeOf<BufferSrv>());
        Assert.AreEqual(32, Unsafe.SizeOf<BufferUav>());
        Assert.AreEqual(24, Unsafe.SizeOf<Texture2DArraySrv>());
        Assert.AreEqual(16, Unsafe.SizeOf<Texture2DArrayUav>());

        var srv = default(ShaderResourceViewDesc);
        Assert.AreEqual(4, Offset(&srv, &srv.ViewDimension));
        Assert.AreEqual(8, Offset(&srv, &srv.Shader4ComponentMapping));
        Assert.AreEqual(16, Offset(&srv, &srv.Buffer));

        var uav = default(UnorderedAccessViewDesc);
        Assert.AreEqual(8, Offset(&uav, &uav.Buffer));
        Assert.AreEqual(8, Offset(&uav, &uav.Texture2DArray));
    }

    [TestMethod]
    public void The_root_signature_structs_match_their_headers()
    {
        var parameter = default(RootParameter);
        Assert.AreEqual(32, Unsafe.SizeOf<RootParameter>());
        Assert.AreEqual(8, Offset(&parameter, &parameter.NumDescriptorRanges));
        Assert.AreEqual(16, Offset(&parameter, &parameter.DescriptorRanges));
        Assert.AreEqual(24, Offset(&parameter, &parameter.ShaderVisibility));

        var desc = default(RootSignatureDesc);
        Assert.AreEqual(40, Unsafe.SizeOf<RootSignatureDesc>());
        Assert.AreEqual(8, Offset(&desc, &desc.Parameters));
        Assert.AreEqual(16, Offset(&desc, &desc.NumStaticSamplers));
        Assert.AreEqual(32, Offset(&desc, &desc.Flags));
    }

    [TestMethod]
    public void The_pipeline_descriptions_match_their_headers()
    {
        Assert.AreEqual(16, Unsafe.SizeOf<ShaderBytecode>());
        Assert.AreEqual(56, Unsafe.SizeOf<ComputePipelineStateDesc>());
        Assert.AreEqual(32, Unsafe.SizeOf<StreamOutputDesc>());
        Assert.AreEqual(40, Unsafe.SizeOf<RenderTargetBlendDesc>());
        Assert.AreEqual(328, Unsafe.SizeOf<BlendDesc>());
        Assert.AreEqual(44, Unsafe.SizeOf<RasterizerDesc>());
        Assert.AreEqual(16, Unsafe.SizeOf<DepthStencilOpDesc>());
        Assert.AreEqual(52, Unsafe.SizeOf<DepthStencilDesc>());
        Assert.AreEqual(32, Unsafe.SizeOf<InputElementDesc>());
        Assert.AreEqual(16, Unsafe.SizeOf<InputLayoutDesc>());
        Assert.AreEqual(32, Unsafe.SizeOf<RenderTargetFormats>());
        Assert.AreEqual(656, Unsafe.SizeOf<GraphicsPipelineStateDesc>());

        var compute = default(ComputePipelineStateDesc);
        Assert.AreEqual(8, Offset(&compute, &compute.CS));
        Assert.AreEqual(24, Offset(&compute, &compute.NodeMask));
        Assert.AreEqual(32, Offset(&compute, &compute.CachedPSO));
        Assert.AreEqual(48, Offset(&compute, &compute.Flags));

        var depth = default(DepthStencilDesc);
        Assert.AreEqual(16, Offset(&depth, &depth.StencilReadMask));
        Assert.AreEqual(20, Offset(&depth, &depth.FrontFace));
        Assert.AreEqual(36, Offset(&depth, &depth.BackFace));

        var graphics = default(GraphicsPipelineStateDesc);
        Assert.AreEqual(8, Offset(&graphics, &graphics.VS));
        Assert.AreEqual(24, Offset(&graphics, &graphics.PS));
        Assert.AreEqual(88, Offset(&graphics, &graphics.StreamOutput));
        Assert.AreEqual(120, Offset(&graphics, &graphics.BlendState));
        Assert.AreEqual(448, Offset(&graphics, &graphics.SampleMask));
        Assert.AreEqual(452, Offset(&graphics, &graphics.RasterizerState));
        Assert.AreEqual(496, Offset(&graphics, &graphics.DepthStencilState));
        Assert.AreEqual(552, Offset(&graphics, &graphics.InputLayout));
        Assert.AreEqual(568, Offset(&graphics, &graphics.IBStripCutValue));
        Assert.AreEqual(576, Offset(&graphics, &graphics.NumRenderTargets));
        Assert.AreEqual(580, Offset(&graphics, &graphics.RTVFormats));
        Assert.AreEqual(612, Offset(&graphics, &graphics.DSVFormat));
        Assert.AreEqual(616, Offset(&graphics, &graphics.SampleDesc));
        Assert.AreEqual(624, Offset(&graphics, &graphics.NodeMask));
        Assert.AreEqual(632, Offset(&graphics, &graphics.CachedPSO));
        Assert.AreEqual(648, Offset(&graphics, &graphics.Flags));
    }

    [TestMethod]
    public void Device_loss_results_are_recognised_by_name()
    {
        Assert.IsTrue(DxgiError.IsDeviceLost(DxgiError.DeviceRemoved));
        Assert.IsTrue(DxgiError.IsDeviceLost(DxgiError.DeviceHung));
        Assert.IsFalse(DxgiError.IsDeviceLost(0));
        Assert.IsFalse(DxgiError.IsDeviceLost(unchecked((int)0x80070057)));
        Assert.AreEqual("DXGI_ERROR_DEVICE_REMOVED", DxgiError.Name(DxgiError.DeviceRemoved));
        Assert.AreEqual("HRESULT 0x80070057", DxgiError.Name(unchecked((int)0x80070057)));
    }
}

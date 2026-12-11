using System.Runtime.InteropServices;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.DirectX;
using static TerraFX.Interop.Windows.Windows;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;

namespace Spike;

/// <summary>Renders each graphics pair from the corpus into a 128x128 target with dxc's DXIL and with ours, and compares the pixels.</summary>
public static unsafe class GraphicsTests
{
    const int W = 128, H = 128;
    record Scene(string Name, string Vs, string Ps, (string Sem, DXGI_FORMAT Fmt, uint Off)[] Layout, uint Stride, float[] Verts, int VertCount, float[] Cb);

    static float[] Diag(float x, float y, float z, float w) => new float[] { x, 0, 0, 0, 0, y, 0, 0, 0, 0, z, 0, 0, 0, 0, w };

    static Scene[] Scenes()
    {
        // sprite: textured quad, 2 triangles. vertex = pos.xy, uv.xy, color.rgba
        float[] Q(float x0, float y0, float x1, float y1) => new float[]
        {
            x0,y0, 0,1, 1,1,1,1,   x1,y0, 1,1, 1,0.8f,0.8f,1,   x1,y1, 1,0, 0.8f,1,0.8f,1,
            x0,y0, 0,1, 1,1,1,1,   x1,y1, 1,0, 0.8f,1,0.8f,1,   x0,y1, 0,0, 0.8f,0.8f,1,1,
        };
        var cbSprite = Diag(0.8f, 0.8f, 1, 1).Concat(new float[] { 1, 0.9f, 0.8f, 1 }).ToArray();

        // pbr: front hemisphere of a unit sphere (z >= 0), position(3) normal(3) uv(2)
        var verts = new List<float>(); const int U = 24, V = 12;
        (float, float, float) P(int i, int j) { float th = MathF.PI * 0.5f * j / V, ph = MathF.PI * 2 * i / U; return (MathF.Sin(th) * MathF.Cos(ph), MathF.Sin(th) * MathF.Sin(ph), MathF.Cos(th)); }
        void Add(int i, int j) { var (x, y, z) = P(i, j); verts.AddRange(new[] { x * 0.9f, y * 0.9f, z * 0.9f, x, y, z, i / (float)U, j / (float)V }); }
        for (int j = 0; j < V; j++) for (int i = 0; i < U; i++) { Add(i, j); Add(i + 1, j); Add(i + 1, j + 1); Add(i, j); Add(i + 1, j + 1); Add(i, j + 1); }
        var cbPbr = Diag(1, 1, 0.5f, 1).Concat(Diag(1, 1, 1, 1)).Concat(new float[] { 0, 0, 3, 1, -0.4f, -0.5f, -1, 0, 3, 3, 3, 1, 0.2f, 0.4f, 0, 0 }).ToArray();

        var cbPost = new float[] { 1f / W, 1f / H, 0.5f, 0 };
        return new[]
        {
            new Scene("sprite", "sprite_vs", "sprite_ps", new[] { ("POSITION", DXGI_FORMAT_R32G32_FLOAT, 0u), ("TEXCOORD", DXGI_FORMAT_R32G32_FLOAT, 8u), ("COLOR", DXGI_FORMAT_R32G32B32A32_FLOAT, 16u) }, 32, Q(-0.9f, -0.9f, 0.9f, 0.9f), 6, cbSprite),
            new Scene("pbr", "pbr_vs", "pbr_ps", new[] { ("POSITION", DXGI_FORMAT_R32G32B32_FLOAT, 0u), ("NORMAL", DXGI_FORMAT_R32G32B32_FLOAT, 12u), ("TEXCOORD", DXGI_FORMAT_R32G32_FLOAT, 24u) }, 32, verts.ToArray(), verts.Count / 8, cbPbr),
            new Scene("post", "post_vs", "post_ps", Array.Empty<(string, DXGI_FORMAT, uint)>(), 0, null, 3, cbPost),
        };
    }

    static byte[] Checker()
    {
        var t = new byte[8 * 8 * 4];
        for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++)
        {
            bool a = ((x ^ y) & 1) == 0; int o = (y * 8 + x) * 4;
            t[o] = (byte)(a ? 230 : 40 + x * 8); t[o + 1] = (byte)(a ? 60 + y * 10 : 120); t[o + 2] = (byte)(a ? 40 : 230 - y * 12); t[o + 3] = 255;
        }
        return t;
    }

    static ID3D12RootSignature* MakeRoot(Gpu g)
    {
        var range = new D3D12_DESCRIPTOR_RANGE { RangeType = D3D12_DESCRIPTOR_RANGE_TYPE.D3D12_DESCRIPTOR_RANGE_TYPE_SRV, NumDescriptors = 1, BaseShaderRegister = 0, OffsetInDescriptorsFromTableStart = 0xFFFFFFFF };
        var p = stackalloc D3D12_ROOT_PARAMETER[2];
        p[0].ParameterType = D3D12_ROOT_PARAMETER_TYPE.D3D12_ROOT_PARAMETER_TYPE_CBV; p[0].Descriptor = new D3D12_ROOT_DESCRIPTOR { ShaderRegister = 0 };
        p[1].ParameterType = D3D12_ROOT_PARAMETER_TYPE.D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE; p[1].DescriptorTable = new D3D12_ROOT_DESCRIPTOR_TABLE { NumDescriptorRanges = 1, pDescriptorRanges = &range };
        p[1].ShaderVisibility = D3D12_SHADER_VISIBILITY.D3D12_SHADER_VISIBILITY_PIXEL;
        var s = new D3D12_STATIC_SAMPLER_DESC
        {
            Filter = D3D12_FILTER.D3D12_FILTER_MIN_MAG_MIP_LINEAR, AddressU = D3D12_TEXTURE_ADDRESS_MODE.D3D12_TEXTURE_ADDRESS_MODE_WRAP, AddressV = D3D12_TEXTURE_ADDRESS_MODE.D3D12_TEXTURE_ADDRESS_MODE_WRAP,
            AddressW = D3D12_TEXTURE_ADDRESS_MODE.D3D12_TEXTURE_ADDRESS_MODE_WRAP, MaxLOD = float.MaxValue, ShaderRegister = 0, ShaderVisibility = D3D12_SHADER_VISIBILITY.D3D12_SHADER_VISIBILITY_PIXEL,
        };
        var d = new D3D12_ROOT_SIGNATURE_DESC { NumParameters = 2, pParameters = p, NumStaticSamplers = 1, pStaticSamplers = &s, Flags = D3D12_ROOT_SIGNATURE_FLAGS.D3D12_ROOT_SIGNATURE_FLAG_ALLOW_INPUT_ASSEMBLER_INPUT_LAYOUT };
        return g.RootSig(&d);
    }

    static byte[] Render(Gpu g, ID3D12RootSignature* rs, Scene sc, byte[] vs, byte[] ps)
    {
        // render target + SRV texture
        var hp = new D3D12_HEAP_PROPERTIES { Type = D3D12_HEAP_TYPE_DEFAULT };
        D3D12_RESOURCE_DESC TexDesc(uint w, uint h, D3D12_RESOURCE_FLAGS f) => new()
        {
            Dimension = D3D12_RESOURCE_DIMENSION.D3D12_RESOURCE_DIMENSION_TEXTURE2D, Width = w, Height = h, DepthOrArraySize = 1, MipLevels = 1, Format = DXGI_FORMAT_R8G8B8A8_UNORM,
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 }, Layout = D3D12_TEXTURE_LAYOUT.D3D12_TEXTURE_LAYOUT_UNKNOWN, Flags = f
        };
        var rd = TexDesc(W, H, D3D12_RESOURCE_FLAGS.D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET);
        ID3D12Resource* rt; g.Dev->CreateCommittedResource(&hp, D3D12_HEAP_FLAGS.D3D12_HEAP_FLAG_NONE, &rd, D3D12_RESOURCE_STATE_RENDER_TARGET, null, __uuidof<ID3D12Resource>(), (void**)&rt);
        var td = TexDesc(8, 8, D3D12_RESOURCE_FLAGS.D3D12_RESOURCE_FLAG_NONE);
        ID3D12Resource* tex; g.Dev->CreateCommittedResource(&hp, D3D12_HEAP_FLAGS.D3D12_HEAP_FLAG_NONE, &td, D3D12_RESOURCE_STATE_COPY_DEST, null, __uuidof<ID3D12Resource>(), (void**)&tex);

        // upload checker (row pitch 256)
        var chk = Checker(); var staged = new byte[256 * 8]; for (int y = 0; y < 8; y++) Array.Copy(chk, y * 32, staged, y * 256, 32);
        var upTex = g.Upload(staged);
        var dst = new D3D12_TEXTURE_COPY_LOCATION { pResource = tex, Type = D3D12_TEXTURE_COPY_TYPE.D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX }; dst.SubresourceIndex = 0;
        var srcL = new D3D12_TEXTURE_COPY_LOCATION { pResource = upTex, Type = D3D12_TEXTURE_COPY_TYPE.D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT };
        srcL.PlacedFootprint = new D3D12_PLACED_SUBRESOURCE_FOOTPRINT { Offset = 0, Footprint = new D3D12_SUBRESOURCE_FOOTPRINT { Format = DXGI_FORMAT_R8G8B8A8_UNORM, Width = 8, Height = 8, Depth = 1, RowPitch = 256 } };
        g.Cl->CopyTextureRegion(&dst, 0, 0, 0, &srcL, null);
        g.Barrier(tex, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE);

        // descriptor heaps
        var hd = new D3D12_DESCRIPTOR_HEAP_DESC { Type = D3D12_DESCRIPTOR_HEAP_TYPE.D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV, NumDescriptors = 1, Flags = D3D12_DESCRIPTOR_HEAP_FLAGS.D3D12_DESCRIPTOR_HEAP_FLAG_SHADER_VISIBLE };
        ID3D12DescriptorHeap* srvHeap; g.Dev->CreateDescriptorHeap(&hd, __uuidof<ID3D12DescriptorHeap>(), (void**)&srvHeap);
        var sv = new D3D12_SHADER_RESOURCE_VIEW_DESC { Format = DXGI_FORMAT_R8G8B8A8_UNORM, ViewDimension = D3D12_SRV_DIMENSION.D3D12_SRV_DIMENSION_TEXTURE2D, Shader4ComponentMapping = 0x1688 };
        sv.Texture2D = new D3D12_TEX2D_SRV { MostDetailedMip = 0, MipLevels = 1 };
        g.Dev->CreateShaderResourceView(tex, &sv, srvHeap->GetCPUDescriptorHandleForHeapStart());
        var rd2 = new D3D12_DESCRIPTOR_HEAP_DESC { Type = D3D12_DESCRIPTOR_HEAP_TYPE.D3D12_DESCRIPTOR_HEAP_TYPE_RTV, NumDescriptors = 1 };
        ID3D12DescriptorHeap* rtvHeap; g.Dev->CreateDescriptorHeap(&rd2, __uuidof<ID3D12DescriptorHeap>(), (void**)&rtvHeap);
        var rtv = rtvHeap->GetCPUDescriptorHandleForHeapStart(); g.Dev->CreateRenderTargetView(rt, null, rtv);

        // pipeline state
        var names = sc.Layout.Select(l => Marshal.StringToHGlobalAnsi(l.Sem)).ToArray();
        var elems = new D3D12_INPUT_ELEMENT_DESC[Math.Max(sc.Layout.Length, 1)];
        for (int i = 0; i < sc.Layout.Length; i++)
            elems[i] = new D3D12_INPUT_ELEMENT_DESC { SemanticName = (sbyte*)names[i], SemanticIndex = 0, Format = sc.Layout[i].Fmt, InputSlot = 0, AlignedByteOffset = sc.Layout[i].Off, InputSlotClass = D3D12_INPUT_CLASSIFICATION.D3D12_INPUT_CLASSIFICATION_PER_VERTEX_DATA };
        ID3D12PipelineState* pso;
        fixed (byte* pv = vs) fixed (byte* pp = ps) fixed (D3D12_INPUT_ELEMENT_DESC* pe = elems)
        {
            var d = new D3D12_GRAPHICS_PIPELINE_STATE_DESC
            {
                pRootSignature = rs, VS = new D3D12_SHADER_BYTECODE { pShaderBytecode = pv, BytecodeLength = (nuint)vs.Length }, PS = new D3D12_SHADER_BYTECODE { pShaderBytecode = pp, BytecodeLength = (nuint)ps.Length },
                SampleMask = 0xFFFFFFFF, PrimitiveTopologyType = D3D12_PRIMITIVE_TOPOLOGY_TYPE.D3D12_PRIMITIVE_TOPOLOGY_TYPE_TRIANGLE, NumRenderTargets = 1, SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 },
                InputLayout = new D3D12_INPUT_LAYOUT_DESC { pInputElementDescs = sc.Layout.Length > 0 ? pe : null, NumElements = (uint)sc.Layout.Length },
            };
            d.RasterizerState = new D3D12_RASTERIZER_DESC { FillMode = D3D12_FILL_MODE.D3D12_FILL_MODE_SOLID, CullMode = D3D12_CULL_MODE.D3D12_CULL_MODE_NONE, DepthClipEnable = true };
            d.BlendState.RenderTarget[0].RenderTargetWriteMask = 0xF;
            d.RTVFormats[0] = DXGI_FORMAT_R8G8B8A8_UNORM;
            var hr = g.Dev->CreateGraphicsPipelineState(&d, __uuidof<ID3D12PipelineState>(), (void**)&pso);
            if (hr.FAILED) throw new Exception($"CreateGraphicsPipelineState({sc.Name}): 0x{(uint)hr.Value:X8}");
        }

        ID3D12Resource* vb = sc.Verts != null ? g.Upload(MemoryMarshal.AsBytes(sc.Verts.AsSpan())) : null;
        var cb = g.Upload(MemoryMarshal.AsBytes(sc.Cb.AsSpan()));

        // record
        float* clear = stackalloc float[4] { 0.1f, 0.2f, 0.3f, 1f };
        g.Cl->ClearRenderTargetView(rtv, clear, 0, null);
        g.Cl->SetGraphicsRootSignature(rs); g.Cl->SetPipelineState(pso);
        var heaps = stackalloc ID3D12DescriptorHeap*[1] { srvHeap }; g.Cl->SetDescriptorHeaps(1, heaps);
        g.Cl->SetGraphicsRootConstantBufferView(0, cb->GetGPUVirtualAddress());
        g.Cl->SetGraphicsRootDescriptorTable(1, srvHeap->GetGPUDescriptorHandleForHeapStart());
        var vp = new D3D12_VIEWPORT { Width = W, Height = H, MaxDepth = 1 }; g.Cl->RSSetViewports(1, &vp);
        var sr = new RECT(0, 0, W, H); g.Cl->RSSetScissorRects(1, &sr);
        g.Cl->OMSetRenderTargets(1, &rtv, false, null);
        g.Cl->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY.D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        if (vb != null) { var vbv = new D3D12_VERTEX_BUFFER_VIEW { BufferLocation = vb->GetGPUVirtualAddress(), SizeInBytes = (uint)(sc.Verts.Length * 4), StrideInBytes = sc.Stride }; g.Cl->IASetVertexBuffers(0, 1, &vbv); }
        g.Cl->DrawInstanced((uint)sc.VertCount, 1, 0, 0);

        // readback
        var rb = g.Buffer(W * H * 4, D3D12_HEAP_TYPE_READBACK, D3D12_RESOURCE_STATE_COPY_DEST);
        g.Barrier(rt, D3D12_RESOURCE_STATE_RENDER_TARGET, D3D12_RESOURCE_STATE_COPY_SOURCE);
        var cs = new D3D12_TEXTURE_COPY_LOCATION { pResource = rt, Type = D3D12_TEXTURE_COPY_TYPE.D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX }; cs.SubresourceIndex = 0;
        var cd = new D3D12_TEXTURE_COPY_LOCATION { pResource = rb, Type = D3D12_TEXTURE_COPY_TYPE.D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT };
        cd.PlacedFootprint = new D3D12_PLACED_SUBRESOURCE_FOOTPRINT { Offset = 0, Footprint = new D3D12_SUBRESOURCE_FOOTPRINT { Format = DXGI_FORMAT_R8G8B8A8_UNORM, Width = W, Height = H, Depth = 1, RowPitch = W * 4 } };
        g.Cl->CopyTextureRegion(&cd, 0, 0, 0, &cs, null);
        g.Submit();
        var px = new byte[W * H * 4]; void* mp; var rr = new D3D12_RANGE { Begin = 0, End = (nuint)px.Length };
        rb->Map(0, &rr, &mp); new ReadOnlySpan<byte>(mp, px.Length).CopyTo(px); rb->Unmap(0, null);

        foreach (var n in names) Marshal.FreeHGlobal(n);
        rb->Release(); cb->Release(); if (vb != null) vb->Release(); pso->Release(); rtvHeap->Release(); srvHeap->Release(); upTex->Release(); tex->Release(); rt->Release();
        return px;
    }

    static void WritePpm(string path, byte[] px)
    {
        using var f = File.Create(path); f.Write(System.Text.Encoding.ASCII.GetBytes($"P6\n{W} {H}\n255\n"));
        var rgb = new byte[W * H * 3]; for (int i = 0; i < W * H; i++) { rgb[i * 3] = px[i * 4]; rgb[i * 3 + 1] = px[i * 4 + 1]; rgb[i * 3 + 2] = px[i * 4 + 2]; }
        f.Write(rgb);
    }

    public static bool All(Gpu g, string tag, string dir = "out")
    {
        bool ok = true; var rs = MakeRoot(g);
        foreach (var sc in Scenes())
        {
            var vsD = File.ReadAllBytes($"ref/{sc.Vs}.dxil"); var psD = File.ReadAllBytes($"ref/{sc.Ps}.dxil");
            var vsO = File.ReadAllBytes($"{dir}/{sc.Vs}.dxil"); var psO = File.ReadAllBytes($"{dir}/{sc.Ps}.dxil");
            var a = Render(g, rs, sc, vsD, psD); var b = Render(g, rs, sc, vsO, psO);
            // mixed: our VS with dxc's PS and vice versa, to isolate each stage and exercise stage linking
            var m1 = Render(g, rs, sc, vsO, psD); var m2 = Render(g, rs, sc, vsD, psO);
            // coverage = pixels differing from the clear colour (read from pixel 0, which no scene covers except the fullscreen post pass)
            var clr = new byte[] { a[0], a[1], a[2] }; int covered = 0;     // the drivers round 0.3*255 differently (76 vs 77), so take the corner pixel
            for (int i = 0; i < W * H; i++) if (a[i * 4] != clr[0] || a[i * 4 + 1] != clr[1] || a[i * 4 + 2] != clr[2]) covered++;
            int diff = 0, maxd = 0; for (int i = 0; i < a.Length; i++) { int d = Math.Abs(a[i] - b[i]); if (d != 0) diff++; maxd = Math.Max(maxd, d); }
            bool same = diff == 0 && a.AsSpan().SequenceEqual(m1) && a.AsSpan().SequenceEqual(m2);
            Console.WriteLine($"  {sc.Name,-7} covered={covered,5}px  ours==dxc:{(diff == 0)} (differing bytes {diff}, max delta {maxd})  mixed-stage-pairs-equal:{a.AsSpan().SequenceEqual(m1) && a.AsSpan().SequenceEqual(m2)}");
            WritePpm($"{dir}/{sc.Name}_{tag}_ours.ppm", b); WritePpm($"{dir}/{sc.Name}_{tag}_dxc.ppm", a);
            ok &= same && covered > 100;
        }
        rs->Release();
        return ok;
    }
}

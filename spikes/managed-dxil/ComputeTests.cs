using System.Runtime.InteropServices;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.DirectX;
using static TerraFX.Interop.Windows.Windows;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;

namespace Spike;

/// <summary>Runs the compute shaders from the corpus on a real D3D12 device, once with dxc's DXIL and once with ours, and compares.</summary>
public static unsafe class ComputeTests
{
    // Host-supplied root signature (the spike does not emit RTS0): [0] 2 root constants b0, [1] root SRV t0, [2] root UAV u0.
    static ID3D12RootSignature* MakeRoot(Gpu g)
    {
        var p = stackalloc D3D12_ROOT_PARAMETER[3];
        p[0].ParameterType = D3D12_ROOT_PARAMETER_TYPE.D3D12_ROOT_PARAMETER_TYPE_32BIT_CONSTANTS; p[0].Constants = new D3D12_ROOT_CONSTANTS { ShaderRegister = 0, RegisterSpace = 0, Num32BitValues = 2 };
        p[1].ParameterType = D3D12_ROOT_PARAMETER_TYPE.D3D12_ROOT_PARAMETER_TYPE_SRV; p[1].Descriptor = new D3D12_ROOT_DESCRIPTOR { ShaderRegister = 0 };
        p[2].ParameterType = D3D12_ROOT_PARAMETER_TYPE.D3D12_ROOT_PARAMETER_TYPE_UAV; p[2].Descriptor = new D3D12_ROOT_DESCRIPTOR { ShaderRegister = 0 };
        var d = new D3D12_ROOT_SIGNATURE_DESC { NumParameters = 3, pParameters = p };
        return g.RootSig(&d);
    }

    static ID3D12PipelineState* Pso(Gpu g, ID3D12RootSignature* rs, byte[] dxil)
    {
        fixed (byte* b = dxil)
        {
            var d = new D3D12_COMPUTE_PIPELINE_STATE_DESC { pRootSignature = rs, CS = new D3D12_SHADER_BYTECODE { pShaderBytecode = b, BytecodeLength = (nuint)dxil.Length } };
            ID3D12PipelineState* pso; var hr = g.Dev->CreateComputePipelineState(&d, __uuidof<ID3D12PipelineState>(), (void**)&pso);
            if (hr.FAILED) throw new Exception($"CreateComputePipelineState: 0x{(uint)hr.Value:X8}");
            return pso;
        }
    }

    /// <summary>Dispatches and returns the output buffer bytes.</summary>
    static byte[] Run(Gpu g, ID3D12RootSignature* rs, byte[] dxil, byte[] input, uint scale, uint count, int outBytes, int groups)
    {
        var pso = Pso(g, rs, dxil);
        var outBuf = g.Buffer((ulong)outBytes, D3D12_HEAP_TYPE_DEFAULT, D3D12_RESOURCE_STATE_COPY_DEST, uav: true);
        var sentinel = new byte[outBytes]; Array.Fill(sentinel, (byte)0xCD);
        var up = g.Upload(sentinel);
        g.Cl->CopyBufferRegion(outBuf, 0, up, 0, (ulong)outBytes);
        g.Barrier(outBuf, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_UNORDERED_ACCESS);
        ID3D12Resource* inBuf = null, inUp = null;
        if (input != null)
        {
            inBuf = g.Buffer((ulong)input.Length, D3D12_HEAP_TYPE_DEFAULT, D3D12_RESOURCE_STATE_COPY_DEST);
            inUp = g.Upload(input);
            g.Cl->CopyBufferRegion(inBuf, 0, inUp, 0, (ulong)input.Length);
            g.Barrier(inBuf, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE);
        }
        g.Cl->SetComputeRootSignature(rs); g.Cl->SetPipelineState(pso);
        uint* c = stackalloc uint[2] { scale, count }; g.Cl->SetComputeRoot32BitConstants(0, 2, c, 0);
        if (inBuf != null) g.Cl->SetComputeRootShaderResourceView(1, inBuf->GetGPUVirtualAddress());
        g.Cl->SetComputeRootUnorderedAccessView(2, outBuf->GetGPUVirtualAddress());
        g.Cl->Dispatch((uint)groups, 1, 1);
        var bytes = g.ReadBuffer(outBuf, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, outBytes);
        pso->Release(); outBuf->Release(); up->Release(); if (inBuf != null) { inBuf->Release(); inUp->Release(); }
        return bytes;
    }

    public static bool All(Gpu g, string dir = "out")
    {
        bool ok = true; var rs = MakeRoot(g);
        byte[] Dxc(string n) => File.ReadAllBytes($"ref/{n}.dxil");
        byte[] Ours(string n) => File.ReadAllBytes($"{dir}/{n}.dxil");

        // cs_fill: Out[i] = i*3+7 over 4 groups of 64
        {
            var expect = new byte[256 * 4]; for (uint i = 0; i < 256; i++) BitConverter.TryWriteBytes(expect.AsSpan((int)i * 4), i * 3 + 7);
            var a = Run(g, rs, Dxc("cs_fill"), null, 0, 0, expect.Length, 4);
            var b = Run(g, rs, Ours("cs_fill"), null, 0, 0, expect.Length, 4);
            bool okA = a.AsSpan().SequenceEqual(expect), okB = b.AsSpan().SequenceEqual(expect);
            Console.WriteLine($"  cs_fill   dxc-vs-cpu:{(okA ? "ok" : "MISMATCH")}  ours-vs-cpu:{(okB ? "ok" : "MISMATCH")}  ours==dxc:{a.AsSpan().SequenceEqual(b)}");
            ok &= okA && okB;
        }
        // cs_scale: 200 elements dispatched over 256 threads (exercises the early-return branch); tail must stay at the 0xCD sentinel
        {
            const int count = 200, total = 256; float scale = 0.5f;
            var inp = new float[total * 4]; var rnd = new Random(1234); for (int i = 0; i < inp.Length; i++) inp[i] = (float)(rnd.NextDouble() * 8 - 4);
            var inB = MemoryMarshal.AsBytes(inp.AsSpan()).ToArray();
            uint sbits = BitConverter.SingleToUInt32Bits(scale);
            var a = Run(g, rs, Dxc("cs_scale"), inB, sbits, count, total * 16, 4);
            var b = Run(g, rs, Ours("cs_scale"), inB, sbits, count, total * 16, 4);
            bool same = a.AsSpan().SequenceEqual(b);
            double maxErr = 0; bool tailOk = true;
            for (int i = 0; i < total; i++)
            {
                var o = MemoryMarshal.Cast<byte, float>(b.AsSpan(i * 16, 16));
                if (i >= count) { tailOk &= b.AsSpan(i * 16, 16).ToArray().All(x => x == 0xCD); continue; }
                float x = inp[i * 4], y = inp[i * 4 + 1], z = inp[i * 4 + 2], w = inp[i * 4 + 3];
                float[] e = { x * scale, y * scale, z * scale, MathF.Sqrt(x * x + y * y + z * z + w * w) };
                for (int k = 0; k < 4; k++) maxErr = Math.Max(maxErr, Math.Abs(o[k] - e[k]) / Math.Max(1, Math.Abs(e[k])));
            }
            bool okB = maxErr < 1e-5 && tailOk;
            Console.WriteLine($"  cs_scale  ours-vs-cpu maxRelErr={maxErr:E2} tail-untouched:{tailOk}  ours==dxc(bit-exact):{same}");
            ok &= okB && same;
        }
        rs->Release();
        return ok;
    }
}

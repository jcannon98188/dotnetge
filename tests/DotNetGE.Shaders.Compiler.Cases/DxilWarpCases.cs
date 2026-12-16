using System;
using System.Runtime.InteropServices;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>
/// Differential execution of the managed DXIL backend on WARP (ADR 0009, ADR 0020): each compute Shader is emitted, run on the Direct3D 12 software
/// adapter and its results are compared with values the Case computes on the CPU. Windows only; the Cases skip elsewhere.
/// </summary>
public static class DxilWarpCases
{
    private static byte[] Bytes<T>(T[] values)
        where T : unmanaged => MemoryMarshal.AsBytes(values.AsSpan()).ToArray();

    private static T[] Values<T>(byte[] bytes)
        where T : unmanaged => MemoryMarshal.Cast<byte, T>(bytes.AsSpan()).ToArray();

    private static byte[] Container(string wgsl, string entry)
    {
        var shaders = Dxil.EmitsValid(wgsl);
        foreach (var shader in shaders)
        {
            if (shader.Name == entry)
            {
                return shader.Container;
            }
        }

        throw new InvalidOperationException("no entry point named " + entry);
    }

    private static Warp? TryCreate()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("WARP is a Windows Direct3D 12 adapter.");
            return null;
        }

        return Warp.Create();
    }

    [Case]
    public static void Integer_arithmetic_and_control_flow_compute_the_values_the_CPU_computes()
    {
        using var warp = TryCreate();
        if (warp is null)
        {
            return;
        }

        const int count = 256;
        var container = Container(
            """
            @group(0) @binding(0) var<storage, read_write> output: array<u32>;

            @compute @workgroup_size(64)
            fn cs_main(@builtin(global_invocation_id) id: vec3<u32>) {
                var acc = id.x;
                for (var i = 0u; i < 5u; i++) {
                    if ((acc & 1u) == 0u) {
                        acc = acc / 2u + i;
                    } else {
                        acc = acc * 3u + 1u;
                    }
                }
                output[id.x] = acc ^ (id.x << 3u);
            }
            """,
            "cs_main");
        var results = warp.Dispatch(container, [new WarpBuffer(WarpBinding.ReadWrite, 0, 0, new byte[count * 4])], count / 64, 1, 1);

        var expected = new uint[count];
        for (uint x = 0; x < count; x++)
        {
            var acc = x;
            for (uint i = 0; i < 5; i++)
            {
                acc = (acc & 1) == 0 ? acc / 2 + i : (acc * 3) + 1;
            }

            expected[x] = acc ^ (x << 3);
        }

        Assert.SequenceEqual(expected, Values<uint>(results[0]));
    }

    [Case]
    public static void Floating_point_vector_and_builtin_math_compute_the_values_the_CPU_computes()
    {
        using var warp = TryCreate();
        if (warp is null)
        {
            return;
        }

        const int count = 64;
        var container = Container(
            """
            @group(0) @binding(0) var<storage, read> input: array<f32>;
            @group(0) @binding(1) var<storage, read_write> output: array<f32>;

            @compute @workgroup_size(64)
            fn cs_main(@builtin(global_invocation_id) id: vec3<u32>) {
                let v = vec3<f32>(input[id.x], input[id.x] * 2.0, 1.0);
                let w = vec3<f32>(0.5, -1.0, 3.0);
                output[id.x] = dot(v, w) + max(v.x, 4.0) + floor(v.y * 0.25) + sqrt(abs(v.x));
            }
            """,
            "cs_main");
        var input = new float[count];
        for (var i = 0; i < count; i++)
        {
            input[i] = (i * 0.75f) - 10f;
        }

        var results = warp.Dispatch(
            container,
            [new WarpBuffer(WarpBinding.ReadOnly, 0, 0, Bytes(input)), new WarpBuffer(WarpBinding.ReadWrite, 1, 0, new byte[count * 4])],
            1,
            1,
            1);

        var actual = Values<float>(results[0]);
        for (var i = 0; i < count; i++)
        {
            var x = input[i];
            var y = x * 2f;
            var expected = (x * 0.5f) + (y * -1f) + 3f + MathF.Max(x, 4f) + MathF.Floor(y * 0.25f) + MathF.Sqrt(MathF.Abs(x));
            Assert.True(MathF.Abs(actual[i] - expected) <= 1e-4f * Math.Max(1f, MathF.Abs(expected)), $"element {i}: expected {expected}, got {actual[i]}");
        }
    }

    [Case]
    public static void Functions_switches_selects_matrices_and_local_arrays_compute_the_values_the_CPU_computes()
    {
        using var warp = TryCreate();
        if (warp is null)
        {
            return;
        }

        const int count = 64;
        var container = Container(
            """
            @group(0) @binding(0) var<storage, read_write> output: array<i32>;

            fn weight(k: i32) -> i32 {
                switch (k % 4) {
                    case 0: { return 5; }
                    case 1: { return -2; }
                    case 2, 3: { return k; }
                    default: { return 0; }
                }
            }

            @compute @workgroup_size(64)
            fn cs_main(@builtin(global_invocation_id) id: vec3<u32>) {
                var table = array<i32, 4>(3, 1, 4, 1);
                let i = i32(id.x);
                let m = mat2x2<f32>(2.0, 0.0, 0.0, 3.0);
                let v = m * vec2<f32>(f32(i), 1.0);
                var sum = 0;
                for (var j = 0; j < 4; j++) {
                    sum += table[(i + j) % 4] * weight(j + i);
                }
                output[id.x] = select(sum, -sum, (i & 1) == 1) + i32(v.x) + i32(v.y);
            }
            """,
            "cs_main");
        var results = warp.Dispatch(container, [new WarpBuffer(WarpBinding.ReadWrite, 0, 0, new byte[count * 4])], 1, 1, 1);

        int[] table = [3, 1, 4, 1];
        static int Weight(int k) => (k % 4) switch { 0 => 5, 1 => -2, 2 or 3 => k, _ => 0 };
        var expected = new int[count];
        for (var i = 0; i < count; i++)
        {
            var sum = 0;
            for (var j = 0; j < 4; j++)
            {
                sum += table[(i + j) % 4] * Weight(j + i);
            }

            expected[i] = ((i & 1) == 1 ? -sum : sum) + (2 * i) + 3;
        }

        Assert.SequenceEqual(expected, Values<int>(results[0]));
    }

    [Case]
    public static void A_uniform_buffer_and_a_read_modify_write_storage_buffer_compute_the_values_the_CPU_computes()
    {
        using var warp = TryCreate();
        if (warp is null)
        {
            return;
        }

        const int count = 128;
        var container = Container(
            """
            struct Params {
                scale: u32,
                bias: i32,
                limit: u32,
            }

            @group(0) @binding(0) var<uniform> params: Params;
            @group(0) @binding(1) var<storage, read_write> data: array<i32>;

            @compute @workgroup_size(32)
            fn cs_main(@builtin(global_invocation_id) id: vec3<u32>) {
                if (id.x >= params.limit) {
                    return;
                }
                data[id.x] = data[id.x] * i32(params.scale) + params.bias - i32(id.x);
            }
            """,
            "cs_main");
        var data = new int[count];
        for (var i = 0; i < count; i++)
        {
            data[i] = (i * 7) - 100;
        }

        uint[] parameters = [3, unchecked((uint)-5), 100, 0];
        var results = warp.Dispatch(
            container,
            [new WarpBuffer(WarpBinding.Uniform, 0, 0, Bytes(parameters)), new WarpBuffer(WarpBinding.ReadWrite, 1, 0, Bytes(data))],
            count / 32,
            1,
            1);

        var expected = new int[count];
        for (var i = 0; i < count; i++)
        {
            expected[i] = i < 100 ? (data[i] * 3) - 5 - i : data[i];
        }

        Assert.SequenceEqual(expected, Values<int>(results[0]));
    }
}

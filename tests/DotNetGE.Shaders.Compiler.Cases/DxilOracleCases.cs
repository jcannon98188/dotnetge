using System.Collections.Generic;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>
/// The parts the container derives from the module (the shader feature info, the input and output signatures and the pipeline state validation part) are
/// byte-identical to what DXC derives from the equivalent HLSL (ADR 0009, ADR 0020). Every pair here is one Shader written twice. A fragment Shader with varyings that does not read
/// <c>@builtin(position)</c> gets an unused position in its input signature, because Direct3D 12 links fragment inputs to the vertex outputs register for register and the vertex position
/// takes the first; its HLSL twin declares an unused <c>SV_Position</c> first.
/// </summary>
public static class DxilOracleCases
{
    private sealed record Pair(string Wgsl, string Hlsl, string Entry, string Profile);

    private static void AllMatch(IReadOnlyDictionary<string, Pair> pairs)
    {
        var failures = new List<string>();
        foreach (var (name, pair) in pairs)
        {
            try
            {
                var shaders = Dxil.EmitsValid(pair.Wgsl);
                var shader = shaders.Count == 1 ? shaders[0] : shaders[0];
                Dxil.AssertDerivedPartsMatchDxc(shader.Container, Dxil.Dxc(pair.Hlsl, pair.Entry, pair.Profile), name);
            }
            catch (System.Exception exception)
            {
                var message = exception.Message;
                var cut = message.IndexOf("--- ours ---", System.StringComparison.Ordinal);
                failures.Add("--- " + name + " ---\n" + (cut >= 0 ? message[..cut] : message.Split("--- disassembly ---")[0]).Trim());
            }
        }

        Assert.True(failures.Count == 0, failures.Count + " of " + pairs.Count + " Shaders differ from dxc:\n" + string.Join("\n", failures));
    }

    [Case]
    public static void Compute_Shaders_derive_the_same_parts_as_dxc()
    {
        AllMatch(new Dictionary<string, Pair>
        {
            ["storage buffers"] = new(
                "@group(0) @binding(0) var<storage, read> src: array<u32>;\n@group(0) @binding(1) var<storage, read_write> dst: array<u32>;\n@compute @workgroup_size(8, 4, 2) fn main(@builtin(global_invocation_id) id: vec3u) { dst[id.x] = src[id.x] + 1u; }\n",
                "ByteAddressBuffer src : register(t0);\nRWByteAddressBuffer dst : register(u1);\n[numthreads(8, 4, 2)] void main(uint3 id : SV_DispatchThreadID) { dst.Store(id.x * 4, src.Load(id.x * 4) + 1u); }\n",
                "main",
                "cs_6_0"),
            ["uniform and thread ids"] = new(
                "struct P { a: u32, b: u32 }\n@group(0) @binding(0) var<uniform> p: P;\n@group(0) @binding(1) var<storage, read_write> dst: array<u32>;\n@compute @workgroup_size(4) fn main(@builtin(local_invocation_id) l: vec3u, @builtin(workgroup_id) w: vec3u, @builtin(local_invocation_index) i: u32) { dst[i] = p.a + l.x + w.y + p.b; }\n",
                "cbuffer P : register(b0) { uint a; uint b; };\nRWByteAddressBuffer dst : register(u1);\n[numthreads(4, 1, 1)] void main(uint3 l : SV_GroupThreadID, uint3 w : SV_GroupID, uint i : SV_GroupIndex) { dst.Store(i * 4, a + l.x + w.y + b); }\n",
                "main",
                "cs_6_0"),
            ["several spaces"] = new(
                "@group(2) @binding(3) var<storage, read_write> dst: array<f32>;\n@group(1) @binding(5) var<uniform> k: vec4f;\n@compute @workgroup_size(1) fn main() { dst[0] = k.x; }\n",
                "RWByteAddressBuffer dst : register(u3, space2);\ncbuffer K : register(b5, space1) { float4 k; };\n[numthreads(1, 1, 1)] void main() { dst.Store(0, asuint(k.x)); }\n",
                "main",
                "cs_6_0"),
        });
    }

    [Case]
    public static void Signature_edge_cases_derive_the_same_parts_as_dxc()
    {
        AllMatch(new Dictionary<string, Pair>
        {
            ["front facing"] = new(
                "@fragment fn fs(@location(0) x: vec2f, @builtin(front_facing) f: bool) -> @location(0) vec4f { return vec4f(x, select(0.0, 1.0, f), 1.0); }\n",
                "float4 fs(float4 position : SV_Position, float2 x : TEXCOORD0, bool f : SV_IsFrontFace) : SV_Target0 { return float4(x, f ? 1.0 : 0.0, 1.0); }\n",
                "fs",
                "ps_6_0"),
            ["position and a user input"] = new(
                "@fragment fn fs(@builtin(position) p: vec4f, @location(0) x: vec2f) -> @location(0) vec4f { return vec4f(p.xy * x, 0.0, 1.0); }\n",
                "float4 fs(float4 p : SV_Position, float2 x : TEXCOORD0) : SV_Target0 { return float4(p.xy * x, 0, 1); }\n",
                "fs",
                "ps_6_0"),
            ["unused vertex inputs"] = new(
                "@vertex fn vs(@location(0) a: vec4f, @location(1) b: vec4f, @location(2) c: vec2f) -> @builtin(position) vec4f { return b; }\n",
                "float4 vs(float4 a : TEXCOORD0, float4 b : TEXCOORD1, float2 c : TEXCOORD2) : SV_Position { return b; }\n",
                "vs",
                "vs_6_0"),
            ["partly written outputs"] = new(
                "struct O { @builtin(position) p: vec4f, @location(0) a: vec4f, @location(1) b: vec2f }\n@vertex fn vs(@location(0) i: vec4f) -> O { var o: O; o.p = i; o.a = vec4f(i.x, i.y, 0.0, 0.0); o.b = vec2f(i.z, 0.0); return o; }\n",
                "struct O { float4 p : SV_Position; float4 a : TEXCOORD0; float2 b : TEXCOORD1; };\nO vs(float4 i : TEXCOORD0) { O o; o.p = i; o.a = float4(i.x, i.y, 0, 0); o.b = float2(i.z, 0); return o; }\n",
                "vs",
                "vs_6_0"),
            ["integer vertex inputs and loop"] = new(
                "@vertex fn vs(@location(0) n: u32, @location(1) v: vec4f) -> @builtin(position) vec4f { var s = vec4f(0.0); for (var i = 0u; i < n; i++) { s += v; } return s; }\n",
                "float4 vs(uint n : TEXCOORD0, float4 v : TEXCOORD1) : SV_Position { float4 s = float4(0, 0, 0, 0); for (uint i = 0; i < n; i++) { s += v; } return s; }\n",
                "vs",
                "vs_6_0"),
            ["sample interpolation"] = new(
                "@fragment fn fs(@location(0) @interpolate(perspective, sample) a: vec4f) -> @location(0) vec4f { return a; }\n",
                "float4 fs(float4 position : SV_Position, sample float4 a : TEXCOORD0) : SV_Target0 { return a; }\n",
                "fs",
                "ps_6_0"),
            ["vertex with an early return"] = new(
                "struct O { @builtin(position) p: vec4f, @location(0) c: vec4f }\n@vertex fn vs(@location(0) a: vec4f, @location(1) b: vec4f) -> O { var o: O; o.p = a; if (b.x > 0.5) { return o; } o.c = b; return o; }\n",
                "struct O { float4 p : SV_Position; float4 c : TEXCOORD0; };\nO vs(float4 a : TEXCOORD0, float4 b : TEXCOORD1) { O o = (O)0; o.p = a; if (b.x > 0.5) { return o; } o.c = b; return o; }\n",
                "vs",
                "vs_6_0"),
            ["vertex with a dynamic index"] = new(
                "struct O { @builtin(position) p: vec4f, @location(0) c: f32 }\n@vertex fn vs(@location(0) a: vec4f, @location(1) i: u32) -> O { var v = array<f32, 4>(a.x, a.y, a.z, a.w); var o: O; o.p = vec4f(1.0); o.c = v[i & 3u]; return o; }\n",
                "struct O { float4 p : SV_Position; float c : TEXCOORD0; };\nO vs(float4 a : TEXCOORD0, uint i : TEXCOORD1) { float v[4] = { a.x, a.y, a.z, a.w }; O o; o.p = float4(1, 1, 1, 1); o.c = v[i & 3]; return o; }\n",
                "vs",
                "vs_6_0"),
            ["unused fragment output component"] = new(
                "@fragment fn fs(@location(0) a: vec4f) -> @location(0) vec2f { return a.zw; }\n",
                "float2 fs(float4 position : SV_Position, float4 a : TEXCOORD0) : SV_Target0 { return a.zw; }\n",
                "fs",
                "ps_6_0"),
            ["packed scalars and vectors"] = new(
                "struct V { @builtin(position) p: vec4f, @location(0) a: vec3f, @location(1) b: f32, @location(2) c: vec2f, @location(3) d: vec2f, @location(4) @interpolate(flat) e: f32 }\n@vertex fn vs(@location(0) i: vec4f) -> V { var v: V; v.p = i; v.a = i.xyz; v.b = i.w; v.c = i.xy; v.d = i.zw; v.e = i.x; return v; }\n",
                "struct V { float4 p : SV_Position; float3 a : TEXCOORD0; float b : TEXCOORD1; float2 c : TEXCOORD2; float2 d : TEXCOORD3; nointerpolation float e : TEXCOORD4; };\nV vs(float4 i : TEXCOORD0) { V v; v.p = i; v.a = i.xyz; v.b = i.w; v.c = i.xy; v.d = i.zw; v.e = i.x; return v; }\n",
                "vs",
                "vs_6_0"),
            ["packed fragment inputs"] = new(
                "@fragment fn fs(@location(0) a: vec3f, @location(1) b: f32, @location(2) c: vec2f, @location(3) d: vec2f) -> @location(0) vec4f { return vec4f(a, b) + vec4f(c, d); }\n",
                "float4 fs(float4 position : SV_Position, float3 a : TEXCOORD0, float b : TEXCOORD1, float2 c : TEXCOORD2, float2 d : TEXCOORD3) : SV_Target0 { return float4(a, b) + float4(c, d); }\n",
                "fs",
                "ps_6_0"),
            ["inputs declared out of location order"] = new(
                "@fragment fn fs(@location(3) d: vec2f, @location(1) a: vec3f, @location(2) c: f32) -> @location(0) vec4f { return vec4f(a, c) + vec4f(d, 0.0, 0.0); }\n",
                "float4 fs(float4 position : SV_Position, float2 d : TEXCOORD3, float3 a : TEXCOORD1, float c : TEXCOORD2) : SV_Target0 { return float4(a, c) + float4(d, 0, 0); }\n",
                "fs",
                "ps_6_0"),
            ["skipped locations"] = new(
                "@fragment fn fs(@location(1) a: vec2f, @location(4) b: vec2f) -> @location(0) vec4f { return vec4f(a, b); }\n",
                "float4 fs(float4 position : SV_Position, float2 a : TEXCOORD1, float2 b : TEXCOORD4) : SV_Target0 { return float4(a, b); }\n",
                "fs",
                "ps_6_0"),
        });
    }

    [Case]
    public static void Vertex_and_fragment_Shaders_derive_the_same_parts_as_dxc()
    {
        AllMatch(new Dictionary<string, Pair>
        {
            ["vertex with a conditional"] = new(
                "struct O { @builtin(position) p: vec4f, @location(0) c: vec4f }\n@vertex fn vs(@location(0) a: vec4f, @location(1) b: vec4f) -> O { var o: O; o.p = a; if (b.x > 0.5) { o.c = b; } else { o.c = vec4f(0.0); } return o; }\n",
                "struct O { float4 p : SV_Position; float4 c : TEXCOORD0; };\nO vs(float4 a : TEXCOORD0, float4 b : TEXCOORD1) { O o; o.p = a; if (b.x > 0.5) { o.c = b; } else { o.c = float4(0, 0, 0, 0); } return o; }\n",
                "vs",
                "vs_6_0"),
            ["vertex with a matrix"] = new(
                "struct U { m: mat4x4f }\n@group(0) @binding(0) var<uniform> u: U;\nstruct O { @builtin(position) p: vec4f, @location(0) n: vec3f }\n@vertex fn vs(@location(0) a: vec3f, @location(1) n: vec3f) -> O { var o: O; o.p = u.m * vec4f(a, 1.0); o.n = n; return o; }\n",
                "cbuffer U : register(b0) { float4x4 m; };\nstruct O { float4 p : SV_Position; float3 n : TEXCOORD0; };\nO vs(float3 a : TEXCOORD0, float3 n : TEXCOORD1) { O o; o.p = mul(float4(a, 1.0), transpose(m)); o.n = n; return o; }\n",
                "vs",
                "vs_6_0"),
            ["fragment with texture and sampler"] = new(
                "@group(0) @binding(0) var t: texture_2d<f32>;\n@group(0) @binding(1) var s: sampler;\n@fragment fn fs(@location(0) uv: vec2f) -> @location(0) vec4f { return textureSample(t, s, uv); }\n",
                "Texture2D<float4> t : register(t0);\nSamplerState s : register(s1);\nfloat4 fs(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target0 { return t.Sample(s, uv); }\n",
                "fs",
                "ps_6_0"),
            ["fragment with flat and centroid inputs"] = new(
                "@fragment fn fs(@location(0) @interpolate(flat) a: u32, @location(1) @interpolate(linear, centroid) b: vec2f, @location(2) c: vec4f) -> @location(0) vec4f { return vec4f(f32(a)) + c + vec4f(b, 0.0, 0.0); }\n",
                "float4 fs(float4 position : SV_Position, nointerpolation uint a : TEXCOORD0, noperspective centroid float2 b : TEXCOORD1, float4 c : TEXCOORD2) : SV_Target0 { return float4(a, a, a, a) + c + float4(b, 0, 0); }\n",
                "fs",
                "ps_6_0"),
            ["fragment with several targets"] = new(
                "struct Out { @location(0) a: vec4f, @location(1) b: vec4f }\n@fragment fn fs(@location(0) x: vec4f) -> Out { var o: Out; o.a = x; o.b = x * 2.0; return o; }\n",
                "struct Out { float4 a : SV_Target0; float4 b : SV_Target1; };\nOut fs(float4 position : SV_Position, float4 x : TEXCOORD0) { Out o; o.a = x; o.b = x * 2.0; return o; }\n",
                "fs",
                "ps_6_0"),
            ["fragment with uniform and derivatives"] = new(
                "@group(0) @binding(0) var<uniform> k: vec4f;\n@fragment fn fs(@location(0) uv: vec2f) -> @location(0) vec4f { return vec4f(dpdx(uv.x), dpdy(uv.y), k.x, k.w); }\n",
                "cbuffer K : register(b0) { float4 k; };\nfloat4 fs(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target0 { return float4(ddx(uv.x), ddy(uv.y), k.x, k.w); }\n",
                "fs",
                "ps_6_0"),
        });
    }
}

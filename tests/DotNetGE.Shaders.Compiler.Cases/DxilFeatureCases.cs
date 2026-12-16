using System.Collections.Generic;
using System.Linq;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>
/// The constructs the DXIL backend lowers, each as a small Shader the validator has to accept (ADR 0009, ADR 0020). The corpus gate covers breadth; these
/// pin one program per construct family so a regression names the construct that broke.
/// </summary>
public static class DxilFeatureCases
{
    private const string Output = "@group(0) @binding(0) var<storage, read_write> output: array<u32>;\n@group(0) @binding(1) var<storage, read_write> floats: array<f32>;\n";

    private static void AllValid(IReadOnlyDictionary<string, string> programs)
    {
        var failures = new List<string>();
        foreach (var (name, source) in programs)
        {
            try
            {
                Dxil.EmitsValid(source);
            }
            catch (System.Exception exception)
            {
                failures.Add("--- " + name + " ---\n" + exception.Message.Split("--- source ---")[0].Trim());
            }
        }

        Assert.True(failures.Count == 0, failures.Count + " of " + programs.Count + " Shaders failed:\n" + string.Join("\n", failures));
    }

    private static string Compute(string body, string declarations = "") =>
        Output + declarations + "\n@compute @workgroup_size(8, 4, 2)\nfn main(@builtin(global_invocation_id) id: vec3<u32>, @builtin(local_invocation_index) li: u32, @builtin(workgroup_id) wg: vec3<u32>) {\n" + body + "\n}\n";

    [Case]
    public static void Control_flow_constructs_emit_valid_DXIL()
    {
        AllValid(new Dictionary<string, string>
        {
            ["if else"] = Compute("if (id.x > 3u) { output[0] = 1u; } else if (id.y > 2u) { output[0] = 2u; } else { output[0] = 3u; }"),
            ["switch"] = Compute("switch (id.x) { case 0u: { output[0] = 1u; } case 1u, 2u: { output[0] = 2u; } default: { output[0] = 9u; } }"),
            ["loop break continue"] = Compute("var i = 0u; loop { if (i >= 10u) { break; } i = i + 1u; if (i == 3u) { continue; } output[i] = i; }"),
            ["loop continuing break if"] = Compute("var i = 0u; loop { output[i] = i; continuing { i = i + 1u; break if i >= 5u; } }"),
            ["for"] = Compute("for (var i = 0u; i < 8u; i++) { output[i] = i * id.x; }"),
            ["while"] = Compute("var i = 0u; while (i < id.x) { i += 2u; } output[0] = i;"),
            ["nested loops"] = Compute("for (var i = 0u; i < 4u; i++) { for (var j = 0u; j < 4u; j++) { if (j == 2u) { break; } output[i * 4u + j] = j; } }"),
            ["early return"] = Compute("if (id.x == 0u) { return; } output[id.x] = 1u;"),
            ["return in loop"] = Compute("for (var i = 0u; i < 4u; i++) { if (i == id.x) { return; } output[i] = i; }"),
            ["switch in loop with continue"] = Compute("for (var i = 0u; i < 4u; i++) { switch (i) { case 1u: { continue; } default: { output[i] = i; } } }"),
            ["short circuit"] = Compute("if ((id.x > 1u && output[id.x] == 0u) || id.y == 3u) { output[1] = 5u; }"),
            ["helper function with returns"] = Compute(
                "output[0] = pick(id.x);",
                "fn pick(x: u32) -> u32 { if (x > 4u) { return 1u; } for (var i = 0u; i < 3u; i++) { if (i == x) { return i + 10u; } } return 0u; }"),
            ["helper function with pointer"] = Compute(
                "var v = 3u; bump(&v); output[0] = v;",
                "fn bump(p: ptr<function, u32>) { *p = *p + 1u; }"),
            ["discard"] = "@fragment fn main(@builtin(position) p: vec4f) -> @location(0) vec4f { if (p.x > 10.0) { discard; } return vec4f(1.0); }",
        });
    }

    [Case]
    public static void Scalar_vector_and_matrix_arithmetic_emits_valid_DXIL()
    {
        AllValid(new Dictionary<string, string>
        {
            ["integer ops"] = Compute("let a = i32(id.x) - 5; let b = a / 2 + a % 3 - (a << 2u) + (a >> 1u); output[0] = (u32(b) ^ (id.x & 7u)) | (id.y << 3u); output[1] = ~id.x;"),
            ["float ops"] = Compute("let a = f32(id.x) * 0.5 + 1.25; floats[0] = a / 3.0 - a * a + (a % 2.0); floats[1] = -a;"),
            ["comparisons and select"] = Compute("let a = f32(id.x); output[0] = select(1u, 2u, a < 3.0); output[1] = select(0u, 1u, id.x != id.y);"),
            ["bool vectors"] = Compute("let v = vec3<f32>(f32(id.x), 2.0, 3.0) > vec3<f32>(1.0); output[0] = select(0u, 1u, all(v)); output[1] = select(0u, 1u, any(v));"),
            ["vector swizzle and construct"] = Compute("let v = vec4f(f32(id.x), 1.0, 2.0, 3.0); let w = v.wzyx + vec4f(v.xy, v.zw); floats[0] = w.x + w.y + w.z + w.w; var m = v; m.xz = vec2f(7.0, 8.0); m.y = 4.0; floats[1] = m.x + m.y + m.z;"),
            ["matrix multiply"] = Compute("let m = mat4x4f(vec4f(1.0, 0.0, 0.0, 0.0), vec4f(0.0, 2.0, 0.0, 0.0), vec4f(0.0, 0.0, 3.0, 0.0), vec4f(f32(id.x), 0.0, 0.0, 1.0)); let v = m * vec4f(1.0, 2.0, 3.0, 1.0); let n = m * m; floats[0] = v.x + n[3].x; floats[1] = (vec4f(1.0) * m).y;"),
            ["non-square matrices"] = Compute("let a = mat2x3f(vec3f(1.0, 2.0, 3.0), vec3f(4.0, 5.0, 6.0)); let b = mat3x2f(vec2f(1.0, 2.0), vec2f(3.0, 4.0), vec2f(5.0, 6.0)); let c = a * b; floats[0] = c[1][1] + (a * vec2f(1.0, 1.0)).z;"),
            ["conversions and bitcast"] = Compute("let f = f32(id.x); output[0] = u32(f) + bitcast<u32>(f); floats[0] = f32(i32(id.x)) + bitcast<f32>(id.y); output[1] = u32(vec2<i32>(id.xy).x);"),
            ["arrays and structs"] = Compute("var a = array<u32, 4>(1u, 2u, 3u, 4u); a[id.x & 3u] = 9u; var s: S; s.x = a[2]; s.v = vec2f(1.0, 2.0); output[0] = a[id.y & 3u] + s.x; floats[0] = s.v.y;", "struct S { x: u32, v: vec2f }"),
            ["private and constants"] = Compute("count = count + 1u; output[0] = count + K; output[1] = lut[id.x & 3u];", "var<private> count: u32 = 5u;\nconst K = 7u;\nconst lut = array<u32, 4>(10u, 20u, 30u, 40u);"),
        });
    }

    [Case]
    public static void Builtin_functions_emit_valid_DXIL()
    {
        var floatBuiltins = new[]
        {
            "abs(x)", "acos(x)", "asin(x)", "atan(x)", "ceil(x)", "cos(x)", "cosh(x)", "degrees(x)", "exp(x)", "exp2(x)", "floor(x)", "fract(x)", "inverseSqrt(x)", "log(x)", "log2(x)",
            "radians(x)", "round(x)", "saturate(x)", "sign(x)", "sin(x)", "sinh(x)", "sqrt(x)", "tan(x)", "tanh(x)", "trunc(x)", "min(x, 2.0)", "max(x, 2.0)", "clamp(x, 1.0, 2.0)",
            "pow(x, 2.0)", "mix(x, 3.0, 0.25)", "step(1.0, x)", "smoothstep(0.0, 4.0, x)", "fma(x, 2.0, 1.0)",
        };
        var programs = new Dictionary<string, string>();
        foreach (var expression in floatBuiltins)
        {
            programs["f32 " + expression] = Compute("let x = f32(id.x) * 0.25 + 0.5; floats[0] = " + expression + ";");
            programs["vec3 " + expression] = Compute("let x = vec3f(f32(id.x), f32(id.y), 2.0) * 0.25 + 0.5; let r = " + expression.Replace("2.0", "vec3f(2.0)").Replace("1.0", "vec3f(1.0)").Replace("3.0", "vec3f(3.0)").Replace("4.0", "vec3f(4.0)").Replace("0.0", "vec3f(0.0)").Replace("0.25", "vec3f(0.25)") + "; floats[0] = r.x + r.y + r.z;");
        }

        programs["vector geometry"] = Compute("let a = vec3f(f32(id.x), 1.0, 2.0); let b = vec3f(2.0, 3.0, f32(id.y)); floats[0] = dot(a, b) + length(a) + distance(a, b); let n = normalize(a); let c = cross(a, b); let r = reflect(a, n); let f = faceForward(a, b, n); floats[1] = n.x + c.y + r.z + f.x + refract(a, n, 0.5).y;");
        programs["integer builtins"] = Compute("output[0] = min(id.x, 3u) + max(id.y, 2u) + clamp(id.z, 1u, 4u) + abs(id.x) + countOneBits(id.x) + reverseBits(id.y) + countLeadingZeros(id.x) + countTrailingZeros(id.y) + firstLeadingBit(id.x) + firstTrailingBit(id.y);");
        programs["signed integer builtins"] = Compute("let s = i32(id.x) - 4; output[0] = u32(abs(s) + min(s, 2) + max(s, -2) + clamp(s, -1, 1) + sign(s) + countOneBits(s) + firstLeadingBit(s));");
        programs["array length"] = Compute("output[0] = arrayLength(&output) + arrayLength(&floats);");
        programs["transpose"] = Compute("let m = mat2x3f(vec3f(1.0, 2.0, 3.0), vec3f(f32(id.x), 5.0, 6.0)); let t = transpose(m); floats[0] = t[2][1];");
        AllValid(programs);
    }

    [Case]
    public static void Uniform_and_storage_buffer_access_emits_valid_DXIL()
    {
        const string types = "struct Inner { a: vec3f, b: f32 }\nstruct Params { m: mat4x4f, v: vec4f, s: f32, inner: Inner, arr: array<vec4f, 4>, ids: array<u32, 4> }\n";
        AllValid(new Dictionary<string, string>
        {
            ["uniform struct fields"] = Compute("floats[0] = p.m[1].y + p.v.z + p.s + p.inner.a.x + p.inner.b; output[0] = p.ids[1];", types + "@group(1) @binding(0) var<uniform> p: Params;"),
            ["uniform dynamic index"] = Compute("floats[0] = p.arr[id.x].y; floats[1] = p.m[id.y & 3u].z;", types + "@group(1) @binding(0) var<uniform> p: Params;"),
            ["storage struct array"] = Compute("var e = items[id.x]; e.a += 1.0; items[id.x] = e; items[0].v = vec2f(1.0, 2.0);", "struct Item { a: f32, v: vec2f, w: vec3f }\n@group(1) @binding(0) var<storage, read_write> items: array<Item>;"),
            ["storage matrix and vector writes"] = Compute("mats[id.x] = mat3x3f(vec3f(1.0), vec3f(2.0), vec3f(3.0)); vecs[id.x] = vec3f(1.0, 2.0, f32(id.y)); vecs[0].y = 5.0;", "@group(1) @binding(0) var<storage, read_write> mats: array<mat3x3f>;\n@group(1) @binding(1) var<storage, read_write> vecs: array<vec3f>;"),
            ["read only storage"] = Compute("output[id.x] = src[id.x] + src[0];", "@group(1) @binding(0) var<storage, read> src: array<u32>;"),
            ["bindings in several groups"] = Compute("output[0] = a + b;", "@group(1) @binding(0) var<uniform> a: u32;\n@group(2) @binding(5) var<uniform> b: u32;"),
        });
    }

    [Case]
    public static void Texture_and_sampler_operations_emit_valid_DXIL()
    {
        const string bindings = "@group(0) @binding(0) var t: texture_2d<f32>;\n@group(0) @binding(1) var s: sampler;\n@group(0) @binding(2) var d: texture_depth_2d;\n@group(0) @binding(3) var sc: sampler_comparison;\n@group(0) @binding(4) var<storage, read_write> o: array<vec4f>;\n";
        static string Fragment(string body) => bindings + "@fragment fn main(@builtin(position) p: vec4f, @location(0) uv: vec2f) -> @location(0) vec4f {\n" + body + "\n}\n";
        AllValid(new Dictionary<string, string>
        {
            ["sample"] = Fragment("return textureSample(t, s, uv);"),
            ["sample bias"] = Fragment("return textureSampleBias(t, s, uv, 1.0);"),
            ["sample level"] = Fragment("return textureSampleLevel(t, s, uv, 2.0);"),
            ["sample grad"] = Fragment("return textureSampleGrad(t, s, uv, vec2f(0.1), vec2f(0.2));"),
            ["sample offset"] = Fragment("return textureSample(t, s, uv, vec2i(1, -1));"),
            ["sample compare"] = Fragment("return vec4f(textureSampleCompare(d, sc, uv, 0.5));"),
            ["sample compare level"] = Fragment("return vec4f(textureSampleCompareLevel(d, sc, uv, 0.5));"),
            ["load"] = Fragment("return textureLoad(t, vec2i(p.xy), 0);"),
            ["depth load and sample"] = Fragment("return vec4f(textureLoad(d, vec2i(p.xy), 0) + textureSample(d, s, uv));"),
            ["dimensions and levels"] = Fragment("let dim = textureDimensions(t); return vec4f(f32(dim.x), f32(dim.y), f32(textureNumLevels(t)), 0.0);"),
            ["derivatives"] = Fragment("return vec4f(dpdx(uv), dpdy(uv.x), fwidth(uv.y));"),
            ["texture 3d and cube"] = "@group(0) @binding(0) var t3: texture_3d<f32>;\n@group(0) @binding(1) var tc: texture_cube<f32>;\n@group(0) @binding(2) var s: sampler;\n@fragment fn main(@location(0) uv: vec3f) -> @location(0) vec4f { return textureSample(t3, s, uv) + textureSample(tc, s, uv); }\n",
            ["texture 2d array"] = "@group(0) @binding(0) var ta: texture_2d_array<f32>;\n@group(0) @binding(1) var s: sampler;\n@fragment fn main(@location(0) uv: vec2f) -> @location(0) vec4f { return textureSample(ta, s, uv, 2) + textureSampleLevel(ta, s, uv, 1u, 0.0); }\n",
            ["integer texture"] = "@group(0) @binding(0) var t: texture_2d<u32>;\n@fragment fn main(@builtin(position) p: vec4f) -> @location(0) vec4u { return textureLoad(t, vec2i(p.xy), 0); }\n",
            ["storage texture store"] = "@group(0) @binding(0) var st: texture_storage_2d<rgba8unorm, write>;\n@compute @workgroup_size(8, 8) fn main(@builtin(global_invocation_id) id: vec3u) { textureStore(st, vec2i(id.xy), vec4f(1.0, 0.0, 0.5, 1.0)); }\n",
            ["storage texture dimensions"] = "@group(0) @binding(0) var st: texture_storage_2d<rgba32float, write>;\n@group(0) @binding(1) var<storage, read_write> o: array<u32>;\n@compute @workgroup_size(1) fn main() { o[0] = textureDimensions(st).x; }\n",
            ["texture parameter"] = bindings + "fn sample_it(tex: texture_2d<f32>, smp: sampler, uv: vec2f) -> vec4f { return textureSample(tex, smp, uv); }\n@fragment fn main(@location(0) uv: vec2f) -> @location(0) vec4f { return sample_it(t, s, uv); }\n",
        });
    }

    [Case]
    public static void Stage_interfaces_emit_valid_DXIL()
    {
        AllValid(new Dictionary<string, string>
        {
            ["flat and linear interpolation"] = "struct V { @builtin(position) p: vec4f, @location(0) @interpolate(flat) id: u32, @location(1) @interpolate(linear, centroid) l: vec2f, @location(2) @interpolate(perspective, sample) q: vec3f, @location(3) c: vec4f }\n@vertex fn vs(@location(0) a: vec4f) -> V { var v: V; v.p = a; v.id = 3u; v.l = a.xy; v.q = a.xyz; v.c = a; return v; }\n@fragment fn fs(v: V) -> @location(0) vec4f { return vec4f(f32(v.id)) + v.c + vec4f(v.l, v.q.xy); }\n",
            ["front facing and several targets"] = "struct Out { @location(0) a: vec4f, @location(1) b: vec4i, @location(2) c: vec4u }\n@fragment fn fs(@builtin(front_facing) f: bool, @location(0) x: vec2f) -> Out { var o: Out; o.a = vec4f(x, select(0.0, 1.0, f), 1.0); o.b = vec4i(1); o.c = vec4u(2u); return o; }\n",
            ["integer vertex inputs"] = "@vertex fn vs(@location(0) a: vec2u, @location(3) b: vec3i, @location(5) c: f32) -> @builtin(position) vec4f { return vec4f(f32(a.x) + f32(b.y) + c, 0.0, 0.0, 1.0); }\n",
            ["vertex with all system inputs"] = "@vertex fn vs(@builtin(vertex_index) v: u32, @builtin(instance_index) i: u32) -> @builtin(position) vec4f { return vec4f(f32(v), f32(i), 0.0, 1.0); }\n",
            ["partly used outputs"] = "struct V { @builtin(position) p: vec4f, @location(0) a: vec4f, @location(1) b: vec4f }\n@vertex fn vs(@location(0) i: vec4f) -> V { var v: V; v.p = i; v.a = i; return v; }\n",
            ["compute builtins"] = "@group(0) @binding(0) var<storage, read_write> o: array<u32>;\n@compute @workgroup_size(4, 4, 4) fn main(@builtin(local_invocation_id) l: vec3u, @builtin(workgroup_id) w: vec3u, @builtin(global_invocation_id) g: vec3u, @builtin(local_invocation_index) i: u32) { o[i] = l.x + w.y + g.z; }\n",
            ["several entry points"] = "@vertex fn vs() -> @builtin(position) vec4f { return vec4f(0.0); }\n@fragment fn fs() -> @location(0) vec4f { return vec4f(1.0); }\n@compute @workgroup_size(1) fn cs() {}\n",
        });
    }

    [Case]
    public static void Constructs_without_a_DXIL_lowering_are_declined_with_a_diagnostic()
    {
        Dxil.Rejects("var<workgroup> w: array<u32, 4>;\n@group(0) @binding(0) var<storage, read_write> o: array<u32>;\n@compute @workgroup_size(4) fn main(@builtin(local_invocation_index) i: u32) { w[i] = i; workgroupBarrier(); o[i] = w[3 - i]; }\n", "UnsupportedConstruct");
        Dxil.Rejects("@group(0) @binding(0) var<storage, read_write> a: atomic<u32>;\n@compute @workgroup_size(1) fn main() { atomicAdd(&a, 1u); }\n", "UnsupportedConstruct");
        Dxil.Rejects("@group(0) @binding(0) var<storage, read_write> o: array<u32>;\n@compute @workgroup_size(1) fn main(@builtin(num_workgroups) n: vec3u) { o[0] = n.x; }\n", "UnsupportedBuiltin");
        Dxil.Rejects("@fragment fn fs(@builtin(sample_index) s: u32) -> @location(0) vec4f { return vec4f(f32(s)); }\n", "UnsupportedBuiltin");
        Dxil.Rejects("@group(0) @binding(0) var<storage, read_write> o: array<u32>;\n@compute @workgroup_size(1) fn main() { o[0] = pack4x8unorm(vec4f(1.0)); }\n", "UnsupportedBuiltin");
        Dxil.Rejects("@group(0) @binding(0) var t: texture_2d<f32>;\n@group(0) @binding(1) var s: sampler;\n@fragment fn fs() -> @location(0) vec4f { return textureGather(0, t, s, vec2f(0.5)); }\n", "UnsupportedBuiltin");
        Dxil.Rejects("override n: u32;\n@compute @workgroup_size(n) fn main() {}\n", "UnsupportedConstruct");
    }
}

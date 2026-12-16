using DotNetGE.Testing.Cases;

namespace DotNetGE.Shaders.Compiler.Cases;

/// <summary>
/// The managed DXIL backend at its seams (ADR 0009, ADR 0020): the Shader the backend emits is accepted by the DXC validator, and the parts derived from
/// the module are byte-identical to what DXC derives from the equivalent HLSL.
/// </summary>
public static class DxilCases
{
    [Case]
    public static void A_compute_Shader_that_writes_a_storage_buffer_emits_a_container_the_validator_accepts()
    {
        var shaders = Dxil.EmitsValid("""
            @group(0) @binding(0) var<storage, read_write> output: array<u32>;

            @compute @workgroup_size(64)
            fn cs_fill(@builtin(global_invocation_id) id: vec3<u32>) {
                output[id.x] = id.x * 3u + 7u;
            }
            """);

        Assert.Equal(1, shaders.Count);
        Assert.Equal("cs_fill", shaders[0].Name);
        Assert.Equal(ShaderStage.Compute, shaders[0].Stage);
    }

    [Case]
    public static void A_vertex_Shader_derives_the_same_signatures_and_validation_state_as_dxc()
    {
        var shaders = Dxil.EmitsValid("""
            struct VertexOutput {
                @builtin(position) position: vec4<f32>,
                @location(0) color: vec3<f32>,
            }

            @vertex
            fn vs_main(@location(0) position: vec3<f32>, @location(1) color: vec3<f32>) -> VertexOutput {
                var output: VertexOutput;
                output.position = vec4<f32>(position, 1.0);
                output.color = color;
                return output;
            }
            """);

        var expected = Dxil.Dxc("""
            struct VertexInput { float3 position : TEXCOORD0; float3 color : TEXCOORD1; };
            struct VertexOutput { float4 position : SV_Position; float3 color : TEXCOORD0; };
            VertexOutput vs_main(VertexInput input) {
                VertexOutput output;
                output.position = float4(input.position, 1.0);
                output.color = input.color;
                return output;
            }
            """, "vs_main", "vs_6_0");
        Dxil.AssertDerivedPartsMatchDxc(shaders[0].Container, expected, "vs_main");
    }

    [Case]
    public static void A_vertex_Shader_reading_the_vertex_index_derives_the_same_signatures_as_dxc()
    {
        var shaders = Dxil.EmitsValid("""
            struct VsOut {
                @builtin(position) pos: vec4f,
                @location(0) uv: vec2f,
            }

            @vertex
            fn vs(@builtin(vertex_index) i: u32, @builtin(instance_index) n: u32) -> VsOut {
                var o: VsOut;
                let x = f32(i32(i) - 1) + f32(n);
                o.pos = vec4f(x, 0.0, 0.0, 1.0);
                o.uv = vec2f(x, x);
                return o;
            }
            """);

        var expected = Dxil.Dxc("""
            struct VsOut { float4 pos : SV_Position; float2 uv : TEXCOORD0; };
            cbuffer FirstInstance : register(b0, space4000) { uint firstInstance; };
            VsOut vs(uint i : SV_VertexID, uint n : SV_InstanceID) {
                VsOut o;
                float x = (float)((int)i - 1) + (float)(n + firstInstance);
                o.pos = float4(x, 0, 0, 1);
                o.uv = float2(x, x);
                return o;
            }
            """, "vs", "vs_6_0");
        Dxil.AssertDerivedPartsMatchDxc(shaders[0].Container, expected, "vs");
    }

    [Case]
    public static void A_fragment_Shader_writing_depth_and_colour_derives_the_same_signatures_as_dxc()
    {
        var shaders = Dxil.EmitsValid("""
            struct Out {
                @builtin(frag_depth) depth: f32,
                @location(0) color: vec4f,
            }

            @fragment
            fn fs() -> Out {
                return Out(0.5, vec4f(1.0));
            }
            """);

        var expected = Dxil.Dxc("""
            struct Out { float depth : SV_Depth; float4 color : SV_Target0; };
            Out fs() {
                Out o;
                o.depth = 0.5;
                o.color = float4(1, 1, 1, 1);
                return o;
            }
            """, "fs", "ps_6_0");
        Dxil.AssertDerivedPartsMatchDxc(shaders[0].Container, expected, "fs");
    }

    [Case]
    public static void A_fragment_Shader_reading_a_uniform_buffer_derives_the_same_resource_state_as_dxc()
    {
        var shaders = Dxil.EmitsValid("""
            struct Params { a: f32, b: f32, c: vec2f }
            @group(0) @binding(0) var<uniform> params: Params;

            @fragment
            fn fs() -> @location(0) f32 {
                return params.a + params.b + params.c.x;
            }
            """);

        var expected = Dxil.Dxc("""
            cbuffer Params : register(b0) { float a; float b; float2 c; };
            float fs() : SV_Target0 { return a + b + c.x; }
            """, "fs", "ps_6_0");
        Dxil.AssertDerivedPartsMatchDxc(shaders[0].Container, expected, "fs");
    }

    [Case]
    public static void A_fragment_Shader_derives_the_same_signatures_and_validation_state_as_dxc()
    {
        var shaders = Dxil.EmitsValid("""
            @fragment
            fn fs_main(@builtin(position) position: vec4<f32>, @location(0) color: vec3<f32>) -> @location(0) vec4<f32> {
                return vec4<f32>(color * position.x, 1.0);
            }
            """);

        var expected = Dxil.Dxc("""
            float4 fs_main(float4 position : SV_Position, float3 color : TEXCOORD0) : SV_Target0 {
                return float4(color * position.x, 1.0);
            }
            """, "fs_main", "ps_6_0");
        Dxil.AssertDerivedPartsMatchDxc(shaders[0].Container, expected, "fs_main");
    }
}

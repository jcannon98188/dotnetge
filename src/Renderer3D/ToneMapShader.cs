using System.Text;
using DotNetGE.Rhi;

namespace DotNetGE.Renderer3D;

/// <summary>
/// The 3D Renderer's tone-mapping resolve as WGSL source (ADR 0037). The lit pass draws a camera's meshes into a floating-point target, so a surface may be brighter than 1; this shader reads that
/// target back one texel for one pixel, scales it by the camera's exposure, maps it through a fit of the ACES filmic curve (Narkowicz's, per channel) into 0 to 1 and writes it over the
/// presentation target with premultiplied-alpha blending. The target's alpha is what the camera drew: the lit pass writes 1 for an opaque surface and a blended surface leaves its own coverage, so
/// the resolve changes only the texels the camera drew and a texel it left alone keeps what the presentation target held (the camera's clear colour, or an earlier camera's picture). The vertex entry
/// point draws one triangle that covers the target and takes no vertex buffer. Group 0: the camera's exposure (uniform, dynamic offset) and the floating-point target (sampled texture).
/// </summary>
[UnstableApi]
public static class ToneMapShader
{
    /// <summary>The vertex entry point.</summary>
    public const string VertexEntry = "vs";

    /// <summary>The fragment entry point.</summary>
    public const string FragmentEntry = "fs";

    /// <summary>The WGSL source.</summary>
    public const string Wgsl = """
        // The 3D Renderer's tone-mapping resolve (ADR 0037). Group 0 is the camera's exposure (the multiplier in x) and the floating-point target its meshes were drawn into.

        struct Resolve {
            exposure : vec4<f32>,
        }

        @group(0) @binding(0) var<uniform> resolve : Resolve;
        @group(0) @binding(1) var hdr : texture_2d<f32>;

        struct VertexOutput {
            @builtin(position) position : vec4<f32>,
        }

        struct FragmentInput {
            @builtin(position) position : vec4<f32>,
        }

        // One triangle with corners (-1, -1), (3, -1) and (-1, 3) covers the whole target.
        @vertex
        fn vs(@builtin(vertex_index) index : u32) -> VertexOutput {
            var out : VertexOutput;
            out.position = vec4<f32>(select(-1.0, 3.0, index == 1u), select(-1.0, 3.0, index == 2u), 0.0, 1.0);
            return out;
        }

        // Krzysztof Narkowicz's fit of the ACES filmic curve: 0 stays 0, 0.18 comes out as 0.267 and everything from about 16 up is 1.
        fn aces(x : vec3<f32>) -> vec3<f32> {
            let mapped = (x * (x * 2.51 + vec3<f32>(0.03))) / (x * (x * 2.43 + vec3<f32>(0.59)) + vec3<f32>(0.14));
            return clamp(mapped, vec3<f32>(0.0), vec3<f32>(1.0));
        }

        @fragment
        fn fs(input : FragmentInput) -> @location(0) vec4<f32> {
            let texel = textureLoad(hdr, vec2<i32>(i32(input.position.x), i32(input.position.y)), 0);
            let coverage = clamp(texel.w, 0.0, 1.0);
            // The target holds colour that blending has already scaled by coverage, so the curve is applied to the colour of the surface itself and scaled again after.
            let linear = clamp(texel.xyz / max(coverage, 0.0001), vec3<f32>(0.0), vec3<f32>(1000.0)) * resolve.exposure.x;
            return vec4<f32>(aces(linear) * coverage, coverage);
        }
        """;

    /// <summary>The shader as a module for the browser Backend, which takes WGSL source.</summary>
    public static ShaderModuleDescriptor Module() => new(ShaderFormat.Wgsl, Encoding.UTF8.GetBytes(Wgsl), "tone map");
}

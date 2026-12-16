using System.Text;
using DotNetGE.Rhi;

namespace DotNetGE.Renderer2D;

/// <summary>
/// The sprite shader as WGSL source. Engine shaders are meant to ship precompiled (ADR 0009), and the Shader Compiler that does it is build tooling, so a Game takes the SPIR-V or DXIL of this
/// source from its build and gives the module to <see cref="SpriteRenderer"/>; on the browser Backend the source itself is the module (<see cref="Module"/>). The vertex entry point makes the six
/// vertices of a quad from <c>vertex_index</c> and reads the sprite from the instance buffer by <c>instance_index</c>, the fragment entry point multiplies the sampled texel by the tint and
/// drops the fragments that fall outside the camera's viewport.
/// </summary>
[UnstableApi]
public static class SpriteShader
{
    /// <summary>The vertex entry point.</summary>
    public const string VertexEntry = "vs";

    /// <summary>The fragment entry point.</summary>
    public const string FragmentEntry = "fs";

    /// <summary>The WGSL source.</summary>
    public const string Wgsl = """
        // The 2D Renderer's sprite shader (ADR 0010, ADR 0023). Group 0: the camera (uniform, dynamic offset) and the sprites of the frame (read-only storage).
        // Group 1: the atlas page being drawn. Matrices are System.Numerics' row-vector matrices uploaded as they are, which WGSL reads as their transposes, so
        // 'matrix * column' here is 'row * matrix' there.

        struct Camera {
            clip : mat4x4<f32>,
            viewport : vec4<f32>,
        }

        struct Sprite {
            model : mat4x4<f32>,
            rect : vec4<f32>,
            uv : vec4<f32>,
            tint : vec4<f32>,
        }

        @group(0) @binding(0) var<uniform> camera : Camera;
        @group(0) @binding(1) var<storage, read> sprites : array<Sprite>;
        @group(1) @binding(0) var page : texture_2d<f32>;
        @group(1) @binding(1) var page_sampler : sampler;

        struct VertexOutput {
            @builtin(position) position : vec4<f32>,
            @location(0) uv : vec2<f32>,
            @location(1) tint : vec4<f32>,
        }

        struct FragmentInput {
            @builtin(position) position : vec4<f32>,
            @location(0) uv : vec2<f32>,
            @location(1) tint : vec4<f32>,
        }

        @vertex
        fn vs(@builtin(vertex_index) vertex : u32, @builtin(instance_index) instance : u32) -> VertexOutput {
            // Two triangles over the corners 0 (left, bottom), 1 (right, bottom), 2 (left, top) and 3 (right, top).
            var corners = array<u32, 6>(0u, 1u, 2u, 2u, 1u, 3u);
            let corner = corners[vertex];
            let across = f32(corner & 1u);
            let up = f32((corner >> 1u) & 1u);
            let sprite = sprites[instance];
            let local = vec4<f32>(
                mix(sprite.rect.x, sprite.rect.z, across),
                mix(sprite.rect.y, sprite.rect.w, up),
                0.0,
                1.0);
            var out : VertexOutput;
            out.position = camera.clip * (sprite.model * local);
            out.uv = vec2<f32>(mix(sprite.uv.x, sprite.uv.z, across), mix(sprite.uv.w, sprite.uv.y, up));
            out.tint = sprite.tint;
            return out;
        }

        @fragment
        fn fs(input : FragmentInput) -> @location(0) vec4<f32> {
            let texel = textureSample(page, page_sampler, input.uv);
            let inside = input.position.x >= camera.viewport.x && input.position.x < camera.viewport.z
                && input.position.y >= camera.viewport.y && input.position.y < camera.viewport.w;
            if (!inside) {
                discard;
            }

            return texel * input.tint;
        }
        """;

    /// <summary>The shader as a module for the browser Backend, which takes WGSL source.</summary>
    public static ShaderModuleDescriptor Module() => new(ShaderFormat.Wgsl, Encoding.UTF8.GetBytes(Wgsl), "sprites");
}

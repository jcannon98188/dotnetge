using System.Text;
using DotNetGE.Rhi;

namespace DotNetGE.Gui.Renderer;

/// <summary>
/// The GUI shader as WGSL source. Engine shaders are meant to ship precompiled (ADR 0009), so a Game takes the SPIR-V or DXIL of this source from its build and gives the module to
/// <see cref="GuiRenderer"/>; on the browser Backend the source itself is the module (<see cref="Module"/>). The vertex entry point makes the six vertices of a quad from <c>vertex_index</c> and
/// reads the quad from the instance buffer by <c>instance_index</c>; the fragment entry point reads the texture bound for the batch and, by the quad's mode, draws its colour (0), the texel
/// times its colour (1, an image) or its colour with the texel's red channel as coverage (2, a glyph of a bitmap atlas).
/// </summary>
[UnstableApi]
public static class GuiShader
{
    /// <summary>The vertex entry point.</summary>
    public const string VertexEntry = "vs";

    /// <summary>The fragment entry point.</summary>
    public const string FragmentEntry = "fs";

    /// <summary>The WGSL source.</summary>
    public const string Wgsl = """
        // The GUI Renderer's shader (ADR 0012). Group 0: the target size in pixels (uniform) and the quads of the frame (read-only storage).
        // Group 1: the texture being drawn from and its sampler.

        struct View {
            size : vec4<f32>,
        }

        struct Quad {
            rect : vec4<f32>,
            uv : vec4<f32>,
            color : vec4<f32>,
            mode : vec4<u32>,
        }

        @group(0) @binding(0) var<uniform> view : View;
        @group(0) @binding(1) var<storage, read> quads : array<Quad>;
        @group(1) @binding(0) var page : texture_2d<f32>;
        @group(1) @binding(1) var page_sampler : sampler;

        struct VertexOutput {
            @builtin(position) position : vec4<f32>,
            @location(0) uv : vec2<f32>,
            @location(1) color : vec4<f32>,
            @location(2) @interpolate(flat) mode : u32,
        }

        struct FragmentInput {
            @location(0) uv : vec2<f32>,
            @location(1) color : vec4<f32>,
            @location(2) @interpolate(flat) mode : u32,
        }

        @vertex
        fn vs(@builtin(vertex_index) vertex : u32, @builtin(instance_index) instance : u32) -> VertexOutput {
            // Two triangles over the corners 0 (left, top), 1 (right, top), 2 (left, bottom) and 3 (right, bottom).
            var corners = array<u32, 6>(0u, 1u, 2u, 2u, 1u, 3u);
            let corner = corners[vertex];
            let across = f32(corner & 1u);
            let down = f32((corner >> 1u) & 1u);
            let quad = quads[instance];
            let pixel = vec2<f32>(mix(quad.rect.x, quad.rect.z, across), mix(quad.rect.y, quad.rect.w, down));
            var out : VertexOutput;
            out.position = vec4<f32>(pixel.x / view.size.x * 2.0 - 1.0, 1.0 - pixel.y / view.size.y * 2.0, 0.0, 1.0);
            out.uv = vec2<f32>(mix(quad.uv.x, quad.uv.z, across), mix(quad.uv.y, quad.uv.w, down));
            out.color = quad.color;
            out.mode = quad.mode.x;
            return out;
        }

        @fragment
        fn fs(input : FragmentInput) -> @location(0) vec4<f32> {
            let texel = textureSampleLevel(page, page_sampler, input.uv, 0.0);
            var result = input.color;
            if (input.mode == 1u) {
                result = texel * input.color;
            } else if (input.mode == 2u) {
                result = vec4<f32>(input.color.rgb, input.color.a * texel.r);
            }

            return result;
        }
        """;

    /// <summary>The shader as a module for the browser Backend, which takes WGSL source.</summary>
    public static ShaderModuleDescriptor Module() => new(ShaderFormat.Wgsl, Encoding.UTF8.GetBytes(Wgsl), "gui");
}

using System.Text;
using DotNetGE.Rhi;

namespace DotNetGE.Renderer2D;

/// <summary>
/// The sprite shader with 2D lighting as WGSL source (ADR 0010): the vertex stage of <see cref="SpriteShader"/> that also hands the fragment stage the world position, and a fragment stage that
/// multiplies the sampled texel and tint by the light that reaches the fragment. The light at a fragment is the ambient colour plus, for each light, its colour times its intensity, a falloff of
/// <c>clamp(1 - d^2 / r^2, 0, 1)^2</c> over the distance d to the light and its radius r, and for a spot light a cone factor that is linear in the cosine of the angle from its direction between
/// the outer and the inner cone; a light that casts shadows reaches the fragment only if no <see cref="LightHull"/> edge crosses the segment between them, and a convex hull does not shadow
/// the fragments inside it. The lights, the hulls and the edges come from <see cref="SpriteLighting"/> in storage buffers. Like the sprite shader, a Game takes the SPIR-V or DXIL from its build,
/// and on the browser Backend the source itself is the module (<see cref="Module"/>).
/// </summary>
[UnstableApi]
public static class LitSpriteShader
{
    /// <summary>The vertex entry point.</summary>
    public const string VertexEntry = "vs";

    /// <summary>The fragment entry point.</summary>
    public const string FragmentEntry = "fs";

    /// <summary>The WGSL source.</summary>
    public const string Wgsl = """
        // The 2D Renderer's lit sprite shader (ADR 0010). Group 0: the camera with the ambient light and the counts (uniform, dynamic offset), the sprites of the frame, the lights, the hulls
        // (a first edge and an edge count each) and the edges (the start corner then the end corner, in world units) of the frame, all read-only storage. Group 1: the page being drawn.
        // Matrices are System.Numerics' row-vector matrices uploaded as they are, which WGSL reads as their transposes, so 'matrix * column' here is 'row * matrix' there.

        struct Camera {
            clip : mat4x4<f32>,
            viewport : vec4<f32>,
            ambient : vec4<f32>,
            counts : vec4<u32>,
        }

        struct Sprite {
            model : mat4x4<f32>,
            rect : vec4<f32>,
            uv : vec4<f32>,
            tint : vec4<f32>,
        }

        struct Light {
            position : vec2<f32>,
            direction : vec2<f32>,
            color : vec4<f32>,
            cone : vec4<f32>,
        }

        @group(0) @binding(0) var<uniform> camera : Camera;
        @group(0) @binding(1) var<storage, read> sprites : array<Sprite>;
        @group(0) @binding(2) var<storage, read> lights : array<Light>;
        @group(0) @binding(3) var<storage, read> hulls : array<vec2<u32>>;
        @group(0) @binding(4) var<storage, read> edges : array<vec4<f32>>;
        @group(1) @binding(0) var page : texture_2d<f32>;
        @group(1) @binding(1) var page_sampler : sampler;

        struct VertexOutput {
            @builtin(position) position : vec4<f32>,
            @location(0) uv : vec2<f32>,
            @location(1) tint : vec4<f32>,
            @location(2) world : vec2<f32>,
        }

        struct FragmentInput {
            @builtin(position) position : vec4<f32>,
            @location(0) uv : vec2<f32>,
            @location(1) tint : vec4<f32>,
            @location(2) world : vec2<f32>,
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
            let placed = sprite.model * local;
            var out : VertexOutput;
            out.position = camera.clip * placed;
            out.uv = vec2<f32>(mix(sprite.uv.x, sprite.uv.z, across), mix(sprite.uv.w, sprite.uv.y, up));
            out.tint = sprite.tint;
            out.world = placed.xy;
            return out;
        }

        fn cross2(a : vec2<f32>, b : vec2<f32>) -> f32 {
            return (a.x * b.y) - (a.y * b.x);
        }

        // Whether the point is on the inner side of, or on, every edge of the hull (the hulls run counter-clockwise): inside a convex hull.
        fn inside_hull(point : vec2<f32>, first : u32, count : u32) -> bool {
            var inside = true;
            for (var e = first; e < first + count; e = e + 1u) {
                let edge = edges[e];
                if (cross2(edge.zw - edge.xy, point - edge.xy) < 0.0) {
                    inside = false;
                }
            }

            return inside;
        }

        // Whether an edge of a hull the point is not inside crosses the segment from the point to the light.
        fn shadowed(point : vec2<f32>, light : vec2<f32>) -> bool {
            let toward = light - point;
            var hit = false;
            for (var h = 0u; h < camera.counts.y; h = h + 1u) {
                let range = hulls[h];
                if (!inside_hull(point, range.x, range.y)) {
                    for (var e = range.x; e < range.x + range.y; e = e + 1u) {
                        let edge = edges[e];
                        let along = edge.zw - edge.xy;
                        let denominator = cross2(toward, along);
                        if (denominator != 0.0) {
                            let start = edge.xy - point;
                            let t = cross2(start, along) / denominator;
                            let u = cross2(start, toward) / denominator;
                            if (t > 0.0 && t < 1.0 && u >= 0.0 && u <= 1.0) {
                                hit = true;
                            }
                        }
                    }
                }
            }

            return hit;
        }

        @fragment
        fn fs(input : FragmentInput) -> @location(0) vec4<f32> {
            let texel = textureSample(page, page_sampler, input.uv);
            let inside = input.position.x >= camera.viewport.x && input.position.x < camera.viewport.z
                && input.position.y >= camera.viewport.y && input.position.y < camera.viewport.w;
            if (!inside) {
                discard;
            }

            var light_color = camera.ambient.xyz;
            for (var i = 0u; i < camera.counts.x; i = i + 1u) {
                let light = lights[i];
                let toward = light.position - input.world;
                let distance_squared = dot(toward, toward);
                let radius = light.color.w;
                var reach = clamp(1.0 - (distance_squared / (radius * radius)), 0.0, 1.0);
                reach = reach * reach;
                if (reach > 0.0 && light.cone.z > 0.5 && distance_squared > 0.0) {
                    let cosine = dot(-toward, light.direction) / sqrt(distance_squared);
                    reach = reach * clamp((cosine - light.cone.y) / (light.cone.x - light.cone.y), 0.0, 1.0);
                }

                if (reach > 0.0 && light.cone.w > 0.5 && shadowed(input.world, light.position)) {
                    reach = 0.0;
                }

                light_color = light_color + (light.color.xyz * reach);
            }

            return vec4<f32>(texel.rgb * input.tint.rgb * light_color, texel.a * input.tint.a);
        }
        """;

    /// <summary>The shader as a module for the browser Backend, which takes WGSL source.</summary>
    public static ShaderModuleDescriptor Module() => new(ShaderFormat.Wgsl, Encoding.UTF8.GetBytes(Wgsl), "lit sprites");
}

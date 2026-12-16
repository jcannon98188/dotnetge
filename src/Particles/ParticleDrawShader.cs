using System.Text;
using DotNetGE.Rhi;

namespace DotNetGE.Particles;

/// <summary>
/// The draw shader as WGSL source (ADR 0014): one instanced draw per Emitter over its slice's full capacity, six vertices an instance, the instance index being the slot. A slot that is dead, or whose block
/// has no Emitter, collapses to a point in the vertex stage so the rasterizer drops it. A live slot becomes a quad facing the camera, scaled by the Emitter's size curve and tinted by its color gradient (both
/// baked to lookup tables), optionally stretched along its velocity, and showing the frame of the flipbook that its age asks for. The fragment entry point multiplies the texel by the tint and drops the
/// fragments outside the camera's viewport. Premultiplied Emitters scale the color by its alpha here, so the three blend modes differ only in pipeline state.
/// </summary>
[UnstableApi]
public static class ParticleDrawShader
{
    /// <summary>The vertex entry point.</summary>
    public const string VertexEntry = "vs";

    /// <summary>The fragment entry point.</summary>
    public const string FragmentEntry = "fs";

    /// <summary>The WGSL source.</summary>
    public const string Wgsl = """
        // The Particle draw shader (ADR 0014). Group 0: the camera (uniform, dynamic offset), the pool, the block-owner table, the per-Emitter table, the color lookup tables (32 per Emitter) and the size
        // lookup tables (32 per Emitter), all read-only storage. Group 1: the Particle texture.

        struct Camera {
            clip : mat4x4<f32>,
            viewport : vec4<f32>,
            right : vec4<f32>,
            up : vec4<f32>,
        }

        struct Emitter {
            slice : vec4<u32>,
            setup : vec4<u32>,
            motion : vec4<f32>,
            accel : vec4<f32>,
            turb : vec4<f32>,
            lives : vec4<f32>,
            sizes : vec4<f32>,
            spins : vec4<f32>,
            shapes : vec4<f32>,
            color_a : vec4<f32>,
            color_b : vec4<f32>,
            plane0 : vec4<f32>,
            plane1 : vec4<f32>,
            look : vec4<f32>,    // velocity stretch, flipbook columns, flipbook rows, blend
            world : mat4x4<f32>,
        }

        struct Particle {
            a : vec4<f32>,
            b : vec4<f32>,
            c : vec4<f32>,
            d : vec4<f32>,
        }

        @group(0) @binding(0) var<uniform> camera : Camera;
        @group(0) @binding(1) var<storage, read> pool : array<Particle>;
        @group(0) @binding(2) var<storage, read> owners : array<u32>;
        @group(0) @binding(3) var<storage, read> emitters : array<Emitter>;
        @group(0) @binding(4) var<storage, read> color_lut : array<vec4<f32>>;
        @group(0) @binding(5) var<storage, read> size_lut : array<f32>;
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
            var out : VertexOutput;
            out.position = vec4<f32>(0.0, 0.0, 0.0, 1.0);
            out.uv = vec2<f32>(0.0, 0.0);
            out.tint = vec4<f32>(0.0, 0.0, 0.0, 0.0);
            let owner = owners[instance / 64u];
            let p = pool[instance];
            if (owner == 0u || !(p.a.w < p.b.w)) {
                return out;
            }

            let which = owner - 1u;
            let e = emitters[which];
            let fraction = p.a.w / p.b.w;
            let at = fraction * 31.0;
            let low = min(u32(floor(at)), 31u);
            let high = min(low + 1u, 31u);
            let blend = at - floor(at);
            let base = which * 32u;
            let size = p.c.z * mix(size_lut[base + low], size_lut[base + high], blend);
            var tint = p.d * mix(color_lut[base + low], color_lut[base + high], blend);
            if (e.look.w == 1.0) {
                tint = vec4<f32>(tint.xyz * tint.w, tint.w);
            }

            var center = p.a.xyz;
            var velocity = p.b.xyz;
            if ((e.setup.y & 2u) != 0u) {
                center = (e.world * vec4<f32>(center, 1.0)).xyz;
                velocity = (e.world * vec4<f32>(velocity, 0.0)).xyz;
            }

            // Two triangles over the corners 0 (left, bottom), 1 (right, bottom), 2 (left, top) and 3 (right, top).
            var corners = array<u32, 6>(0u, 1u, 2u, 2u, 1u, 3u);
            let corner = corners[vertex];
            let across = f32(corner & 1u);
            let up = f32((corner >> 1u) & 1u);
            let lx = across - 0.5;
            let ly = up - 0.5;
            let turn = cos(p.c.x);
            let spin = sin(p.c.x);
            let qx = lx * turn - ly * spin;
            let qy = lx * spin + ly * turn;
            var offset = (camera.right.xyz * qx + camera.up.xyz * qy) * size;
            if (e.look.x > 0.0) {
                let vx = dot(velocity, camera.right.xyz);
                let vy = dot(velocity, camera.up.xyz);
                let speed = sqrt(vx * vx + vy * vy);
                if (speed > 0.000001) {
                    let ux = vx / speed;
                    let uy = vy / speed;
                    let along = lx * size * (1.0 + e.look.x * speed);
                    let side = ly * size;
                    offset = camera.right.xyz * (ux * along - uy * side) + camera.up.xyz * (uy * along + ux * side);
                }
            }

            let columns = max(u32(e.look.y), 1u);
            let rows = max(u32(e.look.z), 1u);
            let frames = columns * rows;
            let frame = min(u32(floor(fraction * f32(frames))), frames - 1u);
            out.position = camera.clip * vec4<f32>(center + offset, 1.0);
            out.uv = vec2<f32>((f32(frame % columns) + across) / f32(columns), (f32(frame / columns) + 1.0 - up) / f32(rows));
            out.tint = tint;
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
    public static ShaderModuleDescriptor Module() => new(ShaderFormat.Wgsl, Encoding.UTF8.GetBytes(Wgsl), "particles");
}

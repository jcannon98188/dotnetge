using System.Text;
using DotNetGE.Rhi;

namespace DotNetGE.Renderer3D;

/// <summary>
/// The 3D Renderer's forward PBR shader as WGSL source (ADR 0010). Engine shaders are meant to ship precompiled (ADR 0009), and the Shader Compiler that does it is build tooling, so a Game takes
/// the SPIR-V or DXIL of this source from its build and gives the module to <see cref="MeshRenderer"/>; on the browser Backend the source itself is the module (<see cref="Module"/>). The vertex
/// entry point places a mesh's vertex by the model matrix of the object that <c>instance_index</c> names; the fragment entry point lights the surface with glTF's metallic-roughness model
/// (Cook-Torrance with GGX, Smith-Schlick geometry and Schlick's Fresnel): the ambient light, one directional light with an optional shadow, and up to eight point lights. Colour comes out linear
/// and unbounded, into the floating-point target of the <see cref="MeshRenderer"/>, which <see cref="ToneMapShader"/> resolves to the presentation target (ADR 0037): this shader does no tone mapping.
/// </summary>
[UnstableApi]
public static class PbrShader
{
    /// <summary>The vertex entry point.</summary>
    public const string VertexEntry = "vs";

    /// <summary>The fragment entry point.</summary>
    public const string FragmentEntry = "fs";

    private const string Declarations = """
        // The 3D Renderer's forward PBR shader (ADR 0010, ADR 0011, ADR 0023). Matrices are System.Numerics' row-vector matrices uploaded as they are, which WGSL reads as their
        // transposes, so 'matrix * column' here is 'row * matrix' there. Group 0 is the frame: the camera, the objects and the lights of the frame, and the shadow map. Group 1 is one material.

        struct Frame {
            view_proj : mat4x4<f32>,
            sun_view_proj : mat4x4<f32>,
            camera : vec4<f32>,
            viewport : vec4<f32>,
            ambient : vec4<f32>,
            sun_dir : vec4<f32>,
            sun_color : vec4<f32>,
            shadow : vec4<f32>,
            counts : vec4<f32>,
        }

        struct Object {
            model : mat4x4<f32>,
            normal : mat4x4<f32>,
            flags : vec4<f32>,
        }

        struct Material {
            base_color : vec4<f32>,
            emissive : vec4<f32>,
            factors : vec4<f32>,
            occlusion : vec4<f32>,
        }

        @group(0) @binding(0) var<uniform> frame : Frame;
        @group(0) @binding(1) var<storage, read> objects : array<Object>;
        @group(0) @binding(2) var<storage, read> lights : array<vec4<f32>>;
        @group(0) @binding(3) var shadow_map : texture_2d<f32>;
        @group(1) @binding(0) var<uniform> material : Material;
        @group(1) @binding(1) var base_color_texture : texture_2d<f32>;
        @group(1) @binding(2) var metallic_roughness_texture : texture_2d<f32>;
        @group(1) @binding(3) var normal_texture : texture_2d<f32>;
        @group(1) @binding(4) var emissive_texture : texture_2d<f32>;
        @group(1) @binding(5) var occlusion_texture : texture_2d<f32>;
        @group(1) @binding(6) var base_color_sampler : sampler;
        @group(1) @binding(7) var metallic_roughness_sampler : sampler;
        @group(1) @binding(8) var normal_sampler : sampler;
        @group(1) @binding(9) var emissive_sampler : sampler;
        @group(1) @binding(10) var occlusion_sampler : sampler;

        const PI : f32 = 3.14159265358979;

        struct VertexInput {
            @location(0) position : vec3<f32>,
            @location(1) normal : vec3<f32>,
            @location(2) uv : vec2<f32>,
            @location(3) tangent : vec4<f32>,
            @builtin(instance_index) instance : u32,
        }

        struct VertexOutput {
            @builtin(position) position : vec4<f32>,
            @location(0) world : vec3<f32>,
            @location(1) normal : vec3<f32>,
            @location(2) uv : vec2<f32>,
            @location(3) tangent : vec4<f32>,
            @location(4) receives : f32,
        }

        struct FragmentInput {
            @builtin(position) position : vec4<f32>,
            @builtin(front_facing) front : bool,
            @location(0) world : vec3<f32>,
            @location(1) normal : vec3<f32>,
            @location(2) uv : vec2<f32>,
            @location(3) tangent : vec4<f32>,
            @location(4) receives : f32,
        }
        """;

    private const string PlainVertex = """
        @vertex
        fn vs(input : VertexInput) -> VertexOutput {
            let object = objects[input.instance];
            let world = object.model * vec4<f32>(input.position, 1.0);
            var out : VertexOutput;
            out.position = frame.view_proj * world;
            out.world = world.xyz;
            out.normal = (object.normal * vec4<f32>(input.normal, 0.0)).xyz;
            out.uv = input.uv;
            out.tangent = vec4<f32>((object.model * vec4<f32>(input.tangent.xyz, 0.0)).xyz, input.tangent.w);
            out.receives = object.flags.x;
            return out;
        }
        """;

    // The skinned vertex stage (ADR 0028): the same outputs as the plain one, from a position, normal and tangent that SkinShader.Functions first morphs and then skins, by the object's block of the Skin Palette
    // and the skin's own per-vertex data, both read from storage buffers in group 2 by the vertex's index.
    private const string SkinnedVertex = """
        struct SkinnedVertexInput {
            @location(0) position : vec3<f32>,
            @location(1) normal : vec3<f32>,
            @location(2) uv : vec2<f32>,
            @location(3) tangent : vec4<f32>,
            @builtin(vertex_index) vertex : u32,
            @builtin(instance_index) instance : u32,
        }

        @vertex
        fn vs(input : SkinnedVertexInput) -> VertexOutput {
            let object = objects[input.instance];
            let deformed = deform(input.position, input.normal, input.tangent.xyz, input.vertex, u32(object.flags.y) - 1u);
            let world = object.model * vec4<f32>(deformed.position, 1.0);
            var out : VertexOutput;
            out.position = frame.view_proj * world;
            out.world = world.xyz;
            out.normal = (object.normal * vec4<f32>(deformed.normal, 0.0)).xyz;
            out.uv = input.uv;
            out.tangent = vec4<f32>((object.model * vec4<f32>(deformed.tangent, 0.0)).xyz, input.tangent.w);
            out.receives = object.flags.x;
            return out;
        }
        """;

    private const string Fragment = """
        fn distribution_ggx(n_dot_h : f32, alpha : f32) -> f32 {
            let a2 = alpha * alpha;
            let d = (n_dot_h * n_dot_h) * (a2 - 1.0) + 1.0;
            return a2 / (PI * d * d);
        }

        fn geometry_schlick(n_dot_x : f32, k : f32) -> f32 {
            return n_dot_x / (n_dot_x * (1.0 - k) + k);
        }

        // One light's contribution: radiance is the light's colour and intensity with the falloff applied; an intensity of 1 lights a white diffuse surface that faces the light to white.
        fn shade(n : vec3<f32>, v : vec3<f32>, l : vec3<f32>, radiance : vec3<f32>, diffuse_color : vec3<f32>, f0 : vec3<f32>, roughness : f32) -> vec3<f32> {
            let n_dot_l = max(dot(n, l), 0.0);
            let n_dot_v = max(dot(n, v), 0.0001);
            let h = normalize(v + l);
            let n_dot_h = max(dot(n, h), 0.0);
            let v_dot_h = max(dot(v, h), 0.0);
            let alpha = roughness * roughness;
            let k = (roughness + 1.0) * (roughness + 1.0) / 8.0;
            let d = distribution_ggx(n_dot_h, max(alpha, 0.002));
            let g = geometry_schlick(n_dot_v, k) * geometry_schlick(max(n_dot_l, 0.0001), k);
            let f = f0 + (vec3<f32>(1.0) - f0) * pow(1.0 - v_dot_h, 5.0);
            let specular = (d * g) * f / (4.0 * n_dot_v * max(n_dot_l, 0.0001));
            let diffuse = (vec3<f32>(1.0) - f) * diffuse_color;
            return (diffuse + specular * PI) * radiance * n_dot_l;
        }

        fn shadow_depth(x : i32, y : i32, size : i32) -> f32 {
            return textureLoad(shadow_map, vec2<i32>(clamp(x, 0, size - 1), clamp(y, 0, size - 1)), 0).x;
        }

        // How much of the directional light reaches a point: 1 lit, 0 in shadow, from a 3 by 3 box of the shadow map's texels. The point is pushed out along the normal and the depth
        // compared with a bias, both in the light's own terms, which is how acne is kept off surfaces that face the light at a slant.
        fn sun_visibility(world : vec3<f32>, n : vec3<f32>, n_dot_l : f32) -> f32 {
            let size = i32(frame.shadow.x);
            let pushed = world + n * (frame.shadow.w * (1.0 - n_dot_l));
            let clip = frame.sun_view_proj * vec4<f32>(pushed, 1.0);
            let uv = vec2<f32>(clip.x * 0.5 + 0.5, 0.5 - clip.y * 0.5);
            if (uv.x < 0.0 || uv.x >= 1.0 || uv.y < 0.0 || uv.y >= 1.0 || clip.z > 1.0) {
                return 1.0;
            }

            let depth = clip.z - (frame.shadow.y + frame.shadow.z * (1.0 - n_dot_l));
            let texel = vec2<i32>(i32(floor(uv.x * frame.shadow.x)), i32(floor(uv.y * frame.shadow.x)));
            var lit = 0.0;
            for (var dy = -1; dy <= 1; dy = dy + 1) {
                for (var dx = -1; dx <= 1; dx = dx + 1) {
                    if (depth <= shadow_depth(texel.x + dx, texel.y + dy, size)) {
                        lit = lit + 1.0;
                    }
                }
            }

            return lit / 9.0;
        }

        @fragment
        fn fs(input : FragmentInput) -> @location(0) vec4<f32> {
            // Everything that samples a texture is done first, where the control flow is still uniform.
            let flags = u32(material.factors.w);
            let base_texel = textureSample(base_color_texture, base_color_sampler, input.uv);
            let mr_texel = textureSample(metallic_roughness_texture, metallic_roughness_sampler, input.uv);
            let normal_texel = textureSample(normal_texture, normal_sampler, input.uv);
            let emissive_texel = textureSample(emissive_texture, emissive_sampler, input.uv);
            let occlusion_texel = textureSample(occlusion_texture, occlusion_sampler, input.uv);

            let inside = input.position.x >= frame.viewport.x && input.position.x < frame.viewport.z
                && input.position.y >= frame.viewport.y && input.position.y < frame.viewport.w;
            if (!inside) {
                discard;
            }

            let base = material.base_color * select(vec4<f32>(1.0), base_texel, (flags & 1u) != 0u);
            if ((flags & 32u) != 0u && base.w < material.factors.z) {
                discard;
            }

            let mr = select(vec2<f32>(1.0), mr_texel.yz, (flags & 2u) != 0u);
            let roughness = clamp(material.factors.y * mr.x, 0.04, 1.0);
            let metallic = clamp(material.factors.x * mr.y, 0.0, 1.0);
            let emissive = material.emissive.xyz * select(vec3<f32>(1.0), emissive_texel.xyz, (flags & 8u) != 0u);

            // The shading frame: the interpolated normal, turned to face the viewer on the back of a double-sided surface, and the tangent made square to it.
            var n = normalize(input.normal);
            var t = normalize(input.tangent.xyz);
            if (!input.front) {
                n = -n;
            }

            t = normalize(t - n * dot(n, t));
            var b = cross(n, t) * input.tangent.w;
            if ((flags & 4u) != 0u) {
                let tangent_normal = vec3<f32>((normal_texel.xy * 2.0 - vec2<f32>(1.0)) * material.emissive.w, normal_texel.z * 2.0 - 1.0);
                n = normalize(t * tangent_normal.x + b * tangent_normal.y + n * tangent_normal.z);
            }

            let v = normalize(frame.camera.xyz - input.world);
            let diffuse_color = base.xyz * (1.0 - metallic);
            let f0 = mix(vec3<f32>(0.04), base.xyz, metallic);

            // The occlusion texture's red channel darkens the ambient light only, by the material's strength: 1 + strength * (red - 1).
            let occlusion = select(1.0, 1.0 + material.occlusion.x * (occlusion_texel.x - 1.0), (flags & 128u) != 0u);
            var color = emissive + frame.ambient.xyz * diffuse_color * occlusion;

            if (frame.sun_dir.w > 0.5) {
                let l = normalize(frame.sun_dir.xyz);
                let n_dot_l = max(dot(n, l), 0.0);
                var visibility = 1.0;
                if (frame.camera.w > 0.5 && input.receives > 0.5 && n_dot_l > 0.0) {
                    visibility = sun_visibility(input.world, normalize(input.normal), n_dot_l);
                }

                color = color + shade(n, v, l, frame.sun_color.xyz * visibility, diffuse_color, f0, roughness);
            }

            let point_count = i32(frame.counts.x);
            for (var i = 0; i < point_count; i = i + 1) {
                let position_range = lights[i * 2];
                let light_color = lights[i * 2 + 1].xyz;
                let to_light = position_range.xyz - input.world;
                let distance = max(length(to_light), 0.01);
                let window = clamp(1.0 - pow(distance / position_range.w, 4.0), 0.0, 1.0);
                let falloff = window * window / (distance * distance);
                color = color + shade(n, v, to_light / distance, light_color * falloff, diffuse_color, f0, roughness);
            }

            var alpha = 1.0;
            if ((flags & 64u) != 0u) {
                alpha = base.w;
            }

            return vec4<f32>(color, alpha);
        }
        """;

    /// <summary>The WGSL source.</summary>
    public const string Wgsl = Declarations + "\n\n" + PlainVertex + "\n\n" + Fragment;

    /// <summary>
    /// The WGSL source of the skinned variant (ADR 0028): the same fragment stage and the same groups 0 and 1, and a vertex stage that first adds the morph targets' deltas, weighted by the object's morph weights, and
    /// then blends up to four joint matrices of the object's Skin Palette by the vertex's own weights. Group 2 holds the two storage buffers it reads: binding 0 is the frame's palette blocks (see
    /// <see cref="SkinShader"/>) and binding 1 is the skin's per-vertex data.
    /// </summary>
    public const string SkinnedWgsl = Declarations + "\n\n" + SkinShader.PbrBindings + "\n\n" + SkinShader.Functions + "\n\n" + SkinnedVertex + "\n\n" + Fragment;

    /// <summary>The shader as a module for the browser Backend, which takes WGSL source.</summary>
    public static ShaderModuleDescriptor Module() => new(ShaderFormat.Wgsl, Encoding.UTF8.GetBytes(Wgsl), "pbr");

    /// <summary>The skinned shader as a module for the browser Backend, which takes WGSL source.</summary>
    public static ShaderModuleDescriptor SkinnedModule() => new(ShaderFormat.Wgsl, Encoding.UTF8.GetBytes(SkinnedWgsl), "pbr skinned");
}

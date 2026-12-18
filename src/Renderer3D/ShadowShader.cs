using System.Text;
using DotNetGE.Rhi;

namespace DotNetGE.Renderer3D;

/// <summary>
/// The 3D Renderer's shadow shader as WGSL source (ADR 0010): the depth pass of the directional light. It places each vertex by the model matrix of the object that <c>instance_index</c> names and
/// the light's matrix. The opaque entry point, <see cref="VertexEntry"/>, has no fragment stage: the pipeline writes the depth, 0 to 1 along the light's direction, to a depth texture (with the depth bias of the pass), which the lit shader
/// reads back as the shadow map. The alpha-masked entry points, <see cref="MaskedVertexEntry"/> and <see cref="MaskedFragmentEntry"/>, add a fragment stage that samples the material's base colour and discards what the lit shader
/// discards (ADR 0038), so a cut-out casts the cut-out shadow; they are used only for a material in alpha mask mode, so every other caster is drawn without sampling anything. See <see cref="PbrShader"/>
/// for how a Game takes the shader to its Backend.
/// </summary>
[UnstableApi]
public static class ShadowShader
{
    /// <summary>The vertex entry point.</summary>
    public const string VertexEntry = "vs";

    /// <summary>The vertex entry point of an alpha-masked caster: it also passes the uv on to <see cref="MaskedFragmentEntry"/>, and reads it as vertex attribute 1 beside the position at 0.</summary>
    public const string MaskedVertexEntry = "vs_masked";

    /// <summary>The fragment entry point of an alpha-masked caster, which writes no colour and discards the fragments whose base-colour alpha is below the material's cutoff.</summary>
    public const string MaskedFragmentEntry = "fs_masked";

    private const string Declarations = """
        // The 3D Renderer's shadow pass (ADR 0010). Group 0: the light's matrix (uniform, dynamic offset) and the objects of the frame (read-only storage), the same objects the lit pass reads.
        // Matrices are System.Numerics' row-vector matrices uploaded as they are, which WGSL reads as their transposes.

        struct Light {
            view_proj : mat4x4<f32>,
        }

        struct Object {
            model : mat4x4<f32>,
            normal : mat4x4<f32>,
            flags : vec4<f32>,
        }

        @group(0) @binding(0) var<uniform> light : Light;
        @group(0) @binding(1) var<storage, read> objects : array<Object>;

        struct VertexInput {
            @location(0) position : vec3<f32>,
            @builtin(instance_index) instance : u32,
        }

        struct VertexOutput {
            @builtin(position) position : vec4<f32>,
        }
        """;

    private const string PlainVertex = """
        @vertex
        fn vs(input : VertexInput) -> VertexOutput {
            var out : VertexOutput;
            out.position = light.view_proj * (objects[input.instance].model * vec4<f32>(input.position, 1.0));
            return out;
        }
        """;

    // The skinned vertex stage (ADR 0028): the position morphed and skinned the way the lit shader does it (see SkinShader), so a mesh casts the shadow of the shape it is drawn in.
    private const string SkinnedVertex = """
        struct SkinnedVertexInput {
            @location(0) position : vec3<f32>,
            @builtin(vertex_index) vertex : u32,
            @builtin(instance_index) instance : u32,
        }

        @vertex
        fn vs(input : SkinnedVertexInput) -> VertexOutput {
            let object = objects[input.instance];
            let deformed = deform(input.position, vec3<f32>(0.0), vec3<f32>(0.0), input.vertex, u32(object.flags.y) - 1u);
            var out : VertexOutput;
            out.position = light.view_proj * (object.model * vec4<f32>(deformed.position, 1.0));
            return out;
        }
        """;

    // The alpha-masked entry points (ADR 0038). The material is the lit shader's own: the same uniform, base colour texture and sampler at the same bindings, in the group after the light's (plain) or after the skin's (skinned).
    // The pipeline layout may hold more bindings of the material than these three; the shader reads only these. The alpha is the factor times the texture's alpha when the material has a base colour texture, exactly as in the
    // lit shader, and a fragment below the cutoff is discarded. The texture is sampled before the discard, where the control flow is still uniform.
    private const string MaskedMaterial = """
        struct MaskedMaterial {
            base_color : vec4<f32>,
            emissive : vec4<f32>,
            factors : vec4<f32>,
            occlusion : vec4<f32>,
        }

        struct MaskedVertexOutput {
            @builtin(position) position : vec4<f32>,
            @location(0) uv : vec2<f32>,
        }

        struct MaskedFragmentInput {
            @location(0) uv : vec2<f32>,
        }

        @fragment
        fn fs_masked(input : MaskedFragmentInput) {
            let texel = textureSample(base_color_texture, material_sampler, input.uv);
            let alpha = material.base_color.w * select(1.0, texel.w, (u32(material.factors.w) & 1u) != 0u);
            if (alpha < material.factors.z) {
                discard;
            }
        }
        """;

    private const string PlainMaskedBindings = """
        @group(1) @binding(0) var<uniform> material : MaskedMaterial;
        @group(1) @binding(1) var base_color_texture : texture_2d<f32>;
        @group(1) @binding(6) var material_sampler : sampler;
        """;

    private const string SkinnedMaskedBindings = """
        @group(2) @binding(0) var<uniform> material : MaskedMaterial;
        @group(2) @binding(1) var base_color_texture : texture_2d<f32>;
        @group(2) @binding(6) var material_sampler : sampler;
        """;

    private const string PlainMaskedVertex = """
        struct MaskedVertexInput {
            @location(0) position : vec3<f32>,
            @location(1) uv : vec2<f32>,
            @builtin(instance_index) instance : u32,
        }

        @vertex
        fn vs_masked(input : MaskedVertexInput) -> MaskedVertexOutput {
            var out : MaskedVertexOutput;
            out.position = light.view_proj * (objects[input.instance].model * vec4<f32>(input.position, 1.0));
            out.uv = input.uv;
            return out;
        }
        """;

    private const string SkinnedMaskedVertex = """
        struct SkinnedMaskedVertexInput {
            @location(0) position : vec3<f32>,
            @location(1) uv : vec2<f32>,
            @builtin(vertex_index) vertex : u32,
            @builtin(instance_index) instance : u32,
        }

        @vertex
        fn vs_masked(input : SkinnedMaskedVertexInput) -> MaskedVertexOutput {
            let object = objects[input.instance];
            let deformed = deform(input.position, vec3<f32>(0.0), vec3<f32>(0.0), input.vertex, u32(object.flags.y) - 1u);
            var out : MaskedVertexOutput;
            out.position = light.view_proj * (object.model * vec4<f32>(deformed.position, 1.0));
            out.uv = input.uv;
            return out;
        }
        """;

    /// <summary>
    /// The WGSL source: <see cref="VertexEntry"/>, which has no fragment stage, and the alpha-masked pair <see cref="MaskedVertexEntry"/> and <see cref="MaskedFragmentEntry"/>, whose material is bind group 1 (the light's is
    /// group 0).
    /// </summary>
    public const string Wgsl = Declarations + "\n\n" + PlainVertex + "\n\n" + PlainMaskedBindings + "\n\n" + MaskedMaterial + "\n\n" + PlainMaskedVertex;

    /// <summary>
    /// The WGSL source of the skinned variant (ADR 0028): a vertex stage, and no fragment stage as in <see cref="Wgsl"/>, that morphs and skins the position with the data <see cref="SkinShader"/> describes, which it reads from bind
    /// group 1, and the alpha-masked pair, whose vertex stage deforms the same way and whose material is bind group 2.
    /// </summary>
    public const string SkinnedWgsl = Declarations + "\n\n" + SkinShader.ShadowBindings + "\n\n" + SkinShader.Functions + "\n\n" + SkinnedVertex + "\n\n" + SkinnedMaskedBindings + "\n\n" + MaskedMaterial + "\n\n" + SkinnedMaskedVertex;

    /// <summary>The shader as a module for the browser Backend, which takes WGSL source.</summary>
    public static ShaderModuleDescriptor Module() => new(ShaderFormat.Wgsl, Encoding.UTF8.GetBytes(Wgsl), "shadow");

    /// <summary>The skinned shader as a module for the browser Backend, which takes WGSL source.</summary>
    public static ShaderModuleDescriptor SkinnedModule() => new(ShaderFormat.Wgsl, Encoding.UTF8.GetBytes(SkinnedWgsl), "shadow skinned");
}

using System.Text;
using DotNetGE.Rhi;

namespace DotNetGE.Renderer3D;

/// <summary>
/// The 3D Renderer's shadow shader as WGSL source (ADR 0010): the depth pass of the directional light. It places each vertex by the model matrix of the object that <c>instance_index</c> names and
/// the light's matrix, and writes the depth, 0 to 1 along the light's direction, to a one-channel float target, which the lit shader reads back as the shadow map. See <see cref="PbrShader"/>
/// for how a Game takes the shader to its Backend.
/// </summary>
[UnstableApi]
public static class ShadowShader
{
    /// <summary>The vertex entry point.</summary>
    public const string VertexEntry = "vs";

    /// <summary>The fragment entry point.</summary>
    public const string FragmentEntry = "fs";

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

        struct FragmentInput {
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

    private const string Fragment = """
        @fragment
        fn fs(input : FragmentInput) -> @location(0) vec4<f32> {
            return vec4<f32>(input.position.z, 0.0, 0.0, 1.0);
        }
        """;

    /// <summary>The WGSL source.</summary>
    public const string Wgsl = Declarations + "\n\n" + PlainVertex + "\n\n" + Fragment;

    /// <summary>
    /// The WGSL source of the skinned variant (ADR 0028): the same fragment stage, and a vertex stage that morphs and skins the position with the data <see cref="SkinShader"/> describes, which it reads from bind
    /// group 1.
    /// </summary>
    public const string SkinnedWgsl = Declarations + "\n\n" + SkinShader.ShadowBindings + "\n\n" + SkinShader.Functions + "\n\n" + SkinnedVertex + "\n\n" + Fragment;

    /// <summary>The shader as a module for the browser Backend, which takes WGSL source.</summary>
    public static ShaderModuleDescriptor Module() => new(ShaderFormat.Wgsl, Encoding.UTF8.GetBytes(Wgsl), "shadow");

    /// <summary>The skinned shader as a module for the browser Backend, which takes WGSL source.</summary>
    public static ShaderModuleDescriptor SkinnedModule() => new(ShaderFormat.Wgsl, Encoding.UTF8.GetBytes(SkinnedWgsl), "shadow skinned");
}

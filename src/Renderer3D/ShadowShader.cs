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

    /// <summary>The WGSL source.</summary>
    public const string Wgsl = """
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

        @vertex
        fn vs(input : VertexInput) -> VertexOutput {
            var out : VertexOutput;
            out.position = light.view_proj * (objects[input.instance].model * vec4<f32>(input.position, 1.0));
            return out;
        }

        @fragment
        fn fs(input : FragmentInput) -> @location(0) vec4<f32> {
            return vec4<f32>(input.position.z, 0.0, 0.0, 1.0);
        }
        """;

    /// <summary>The shader as a module for the browser Backend, which takes WGSL source.</summary>
    public static ShaderModuleDescriptor Module() => new(ShaderFormat.Wgsl, Encoding.UTF8.GetBytes(Wgsl), "shadow");
}

namespace DotNetGE.Renderer3D;

/// <summary>
/// The WGSL the skinned variants of the 3D Renderer's shaders share (ADR 0028, ADR 0010): the morph-and-skin function and the two storage buffers it reads, which the lit shader binds as group 2 and the shadow shader
/// as group 1. Neither buffer is a vertex buffer, so the mesh's own vertex layout is unchanged: the vertex stage reads them by the vertex's index.
/// </summary>
/// <remarks>
/// <para>
/// <c>skin_frame</c> is the frame's palette, a list of 4-component vectors made of one block for each skinned object, found from the object's <c>flags.y</c> (the block's first vector's index plus one; 0 means the
/// object is not skinned). A block is a header (the vertex count, 1 when the object has joints and 0 when it has none, the index in <c>skin_asset</c> of the first morph delta, and 0), two vectors of the eight morph
/// weights, and then each joint's skin matrix as four vectors, its rows as <see cref="System.Numerics.Matrix4x4"/> has them.
/// </para>
/// <para>
/// <c>skin_asset</c> is the skin's own data, the same for every object that uses the skin: for each vertex, a vector of four joint indices (as floats) and a vector of four weights; then, for each morph target
/// and each vertex of it, a vector of the position delta and a vector of the normal delta.
/// </para>
/// </remarks>
[UnstableApi]
public static class SkinShader
{
    /// <summary>The bindings the lit shader declares: both buffers in bind group 2.</summary>
    public const string PbrBindings = """
        @group(2) @binding(0) var<storage, read> skin_frame : array<vec4<f32>>;
        @group(2) @binding(1) var<storage, read> skin_asset : array<vec4<f32>>;
        """;

    /// <summary>The bindings the shadow shader declares: both buffers in bind group 1.</summary>
    public const string ShadowBindings = """
        @group(1) @binding(0) var<storage, read> skin_frame : array<vec4<f32>>;
        @group(1) @binding(1) var<storage, read> skin_asset : array<vec4<f32>>;
        """;

    /// <summary>The functions: <c>deform</c> morphs a vertex by its object's weights and then skins it by up to four joint matrices, returning the position, the normal and the tangent in the skeleton's model space.</summary>
    public const string Functions = """
        struct Deformed {
            position : vec3<f32>,
            normal : vec3<f32>,
            tangent : vec3<f32>,
        }

        fn lane(v : vec4<f32>, i : u32) -> f32 {
            return select(select(select(v.x, v.y, i == 1u), v.z, i == 2u), v.w, i == 3u);
        }

        // A morph target moves a vertex by its deltas times the object's weight for it, a weight of 0 being the bind pose; the glTF order is morph first, then skin.
        fn deform(position_in : vec3<f32>, normal_in : vec3<f32>, tangent_in : vec3<f32>, vertex_id : u32, block : u32) -> Deformed {
            let header = skin_frame[block];
            let vertex_count = u32(header.x);
            var position = position_in;
            var normal = normal_in;
            var tangent = tangent_in;
            for (var morph_target = 0u; morph_target < 8u; morph_target = morph_target + 1u) {
                let weight = lane(skin_frame[block + 1u + morph_target / 4u], morph_target % 4u);
                if (weight != 0.0) {
                    let entry = u32(header.z) + (morph_target * vertex_count + vertex_id) * 2u;
                    position = position + weight * skin_asset[entry].xyz;
                    normal = normal + weight * skin_asset[entry + 1u].xyz;
                }
            }

            if (header.y > 0.5) {
                let slot = vertex_id * 2u;
                let joints = skin_asset[slot];
                let weights = skin_asset[slot + 1u];
                var skinned_position = vec3<f32>(0.0);
                var skinned_normal = vec3<f32>(0.0);
                var skinned_tangent = vec3<f32>(0.0);
                for (var influence = 0u; influence < 4u; influence = influence + 1u) {
                    let weight = lane(weights, influence);
                    if (weight > 0.0) {
                        let at = block + 3u + u32(lane(joints, influence)) * 4u;
                        let row0 = skin_frame[at].xyz;
                        let row1 = skin_frame[at + 1u].xyz;
                        let row2 = skin_frame[at + 2u].xyz;
                        let row3 = skin_frame[at + 3u].xyz;
                        skinned_position = skinned_position + weight * (position.x * row0 + position.y * row1 + position.z * row2 + row3);
                        skinned_normal = skinned_normal + weight * (normal.x * row0 + normal.y * row1 + normal.z * row2);
                        skinned_tangent = skinned_tangent + weight * (tangent.x * row0 + tangent.y * row1 + tangent.z * row2);
                    }
                }

                position = skinned_position;
                normal = skinned_normal;
                tangent = skinned_tangent;
            }

            var result : Deformed;
            result.position = position;
            result.normal = normal;
            result.tangent = tangent;
            return result;
        }
        """;
}

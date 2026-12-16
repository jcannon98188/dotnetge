// The triangle with a color per vertex: the fragment stage receives the interpolated color. Same vertices as triangle.wgsl.
// Red at the apex, green at the bottom left corner, blue at the bottom right corner.

struct VertexOutput {
    @builtin(position) position : vec4<f32>,
    @location(0) color : vec3<f32>,
}

// The fragment input names the position although it only reads the color: Direct3D 12 links a vertex output to a fragment input by register, the vertex stage puts the position in
// the first register, and the DXIL backend (like dxc) packs a fragment input signature without the position from register 0, which no vertex output matches.
struct FragmentInput {
    @builtin(position) position : vec4<f32>,
    @location(0) color : vec3<f32>,
}

@vertex
fn vs(@builtin(vertex_index) index : u32) -> VertexOutput {
    var positions = array<vec2<f32>, 3>(
        vec2<f32>(0.0, 0.8),
        vec2<f32>(-0.7, -0.6),
        vec2<f32>(0.6, -0.5));
    var colors = array<vec3<f32>, 3>(
        vec3<f32>(1.0, 0.0, 0.0),
        vec3<f32>(0.0, 1.0, 0.0),
        vec3<f32>(0.0, 0.0, 1.0));
    var out : VertexOutput;
    let p = positions[index];
    out.position = vec4<f32>(p.x, p.y, 0.0, 1.0);
    out.color = colors[index];
    return out;
}

@fragment
fn fs(input : FragmentInput) -> @location(0) vec4<f32> {
    return vec4<f32>(input.color, 1.0);
}

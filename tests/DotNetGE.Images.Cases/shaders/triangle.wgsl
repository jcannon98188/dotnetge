// The first-pixels triangle (ADR 0008, ADR 0009): three hard-coded clip-space vertices picked by vertex_index, one flat color.
// Clip space is WebGPU's: +Y is up, so the apex (0, 0.8) is near the top of the picture.

@vertex
fn vs(@builtin(vertex_index) index : u32) -> @builtin(position) vec4<f32> {
    var positions = array<vec2<f32>, 3>(
        vec2<f32>(0.0, 0.8),
        vec2<f32>(-0.7, -0.6),
        vec2<f32>(0.6, -0.5));
    let p = positions[index];
    return vec4<f32>(p.x, p.y, 0.0, 1.0);
}

@fragment
fn fs() -> @location(0) vec4<f32> {
    return vec4<f32>(1.0, 0.0, 0.0, 1.0);
}

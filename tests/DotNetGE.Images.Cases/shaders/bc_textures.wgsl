// Block-compressed textures (ADR 0037): four 4x4 textures, one BC block each, magnified to four 16x16 cells side by side with a nearest sampler, so every texel of
// every format is one 4x4 square of the picture. The cells are BC1, BC3, BC5 and BC7, left to right. The textures are sampled the way a Renderer samples them
// (textureSampleLevel with a sampler), and the colour target is not sRGB, so what the cell shows is what the block decodes to.

@group(0) @binding(0) var bc1 : texture_2d<f32>;
@group(0) @binding(1) var bc3 : texture_2d<f32>;
@group(0) @binding(2) var bc5 : texture_2d<f32>;
@group(0) @binding(3) var bc7 : texture_2d<f32>;
@group(0) @binding(4) var nearest : sampler;

@vertex
fn vs(@builtin(vertex_index) index : u32) -> @builtin(position) vec4<f32> {
    var corners = array<vec2<f32>, 3>(
        vec2<f32>(-1.0, -1.0),
        vec2<f32>(3.0, -1.0),
        vec2<f32>(-1.0, 3.0));
    let p = corners[index];
    return vec4<f32>(p.x, p.y, 0.0, 1.0);
}

@fragment
fn fs(@builtin(position) position : vec4<f32>) -> @location(0) vec4<f32> {
    let cell = u32(floor(position.x / 16.0));
    let uv = vec2<f32>(position.x - f32(cell) * 16.0, position.y) / 16.0;
    let a = textureSampleLevel(bc1, nearest, uv, 0.0);
    let b = textureSampleLevel(bc3, nearest, uv, 0.0);
    let c = textureSampleLevel(bc5, nearest, uv, 0.0);
    let d = textureSampleLevel(bc7, nearest, uv, 0.0);
    var color = a;
    if (cell == 1u) {
        color = b;
    }
    if (cell == 2u) {
        // BC5 holds red and green; the picture shows them as they are, with blue 0 and alpha 1.
        color = vec4<f32>(c.r, c.g, 0.0, 1.0);
    }
    if (cell == 3u) {
        color = d;
    }
    return color;
}

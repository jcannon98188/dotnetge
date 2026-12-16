// Text from a Glyph Atlas page (ADR 0015). One triangle covers the target; the fragment stage composites every glyph quad over the background in order, so
// the picture does not depend on pipeline blending. Both entry points read the page with textureLoad: the bitmap path reads one texel per pixel (the page holds the
// glyph at its exact size) and the MTSDF path filters bilinearly by hand, which gives the same picture on every adapter.

struct View {
    size : vec2<f32>,
    count : u32,
    unused : u32,
    background : vec4<f32>,
    // x is the distance range of the fields in pixels of the size they were generated at.
    fieldRange : vec4<f32>,
}

struct Quad {
    // The rectangle on the target in pixels: left, top, right, bottom.
    rect : vec4<f32>,
    // The texel rectangle on the page: x, y, width, height.
    tex : vec4<f32>,
    // The colour, straight alpha.
    color : vec4<f32>,
}

@group(0) @binding(0) var<uniform> view : View;
@group(0) @binding(1) var<storage, read> quads : array<Quad>;
@group(0) @binding(2) var page : texture_2d<f32>;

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
fn fs_bitmap(@builtin(position) position : vec4<f32>) -> @location(0) vec4<f32> {
    let p = position.xy;
    var color = view.background.rgb;
    for (var i = 0u; i < view.count; i = i + 1u) {
        let q = quads[i];
        if (p.x >= q.rect.x && p.x < q.rect.z && p.y >= q.rect.y && p.y < q.rect.w) {
            let texel = vec2<i32>(floor(p - q.rect.xy)) + vec2<i32>(q.tex.xy);
            let coverage = textureLoad(page, texel, 0).r * q.color.a;
            color = mix(color, q.color.rgb, coverage);
        }
    }
    return vec4<f32>(color, 1.0);
}

fn median3(a : f32, b : f32, c : f32) -> f32 {
    return max(min(a, b), min(max(a, b), c));
}

fn field_at(texel : vec2<i32>, low : vec2<i32>, high : vec2<i32>) -> vec4<f32> {
    return textureLoad(page, clamp(texel, low, high), 0);
}

@fragment
fn fs_mtsdf(@builtin(position) position : vec4<f32>) -> @location(0) vec4<f32> {
    let p = position.xy;
    var color = view.background.rgb;
    for (var i = 0u; i < view.count; i = i + 1u) {
        let q = quads[i];
        if (p.x >= q.rect.x && p.x < q.rect.z && p.y >= q.rect.y && p.y < q.rect.w) {
            // The pixel centre in texels of the glyph's field, then bilinear taps around it, kept inside the glyph's own texels.
            let at = ((p - q.rect.xy) / (q.rect.zw - q.rect.xy)) * q.tex.zw - vec2<f32>(0.5, 0.5);
            let base = floor(at);
            let f = at - base;
            let low = vec2<i32>(q.tex.xy);
            let high = low + vec2<i32>(q.tex.zw) - vec2<i32>(1, 1);
            let b = vec2<i32>(q.tex.xy) + vec2<i32>(base);
            let t00 = field_at(b, low, high);
            let t10 = field_at(b + vec2<i32>(1, 0), low, high);
            let t01 = field_at(b + vec2<i32>(0, 1), low, high);
            let t11 = field_at(b + vec2<i32>(1, 1), low, high);
            let s = mix(mix(t00, t10, f.x), mix(t01, t11, f.x), f.y);
            let scale = (q.rect.z - q.rect.x) / q.tex.z;
            let signedDistance = (median3(s.r, s.g, s.b) - 0.5) * view.fieldRange.x * scale;
            let coverage = clamp(signedDistance + 0.5, 0.0, 1.0) * q.color.a;
            color = mix(color, q.color.rgb, coverage);
        }
    }
    return vec4<f32>(color, 1.0);
}

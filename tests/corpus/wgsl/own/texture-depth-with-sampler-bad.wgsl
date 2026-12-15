@group(0) @binding(0) var t: texture_depth_2d;
@group(0) @binding(1) var s: sampler;
@fragment fn f() -> @location(0) f32 { return textureSampleCompare(t, s, vec2f(), 0.5); }

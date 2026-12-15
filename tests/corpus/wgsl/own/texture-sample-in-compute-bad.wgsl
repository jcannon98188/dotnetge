@group(0) @binding(0) var t: texture_2d<f32>;
@group(0) @binding(1) var s: sampler;
@compute @workgroup_size(1) fn f() { let a = textureSample(t, s, vec2f()); }

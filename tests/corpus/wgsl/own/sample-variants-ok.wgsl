@group(0) @binding(0) var t: texture_2d<f32>;
@group(0) @binding(1) var a: texture_2d_array<f32>;
@group(0) @binding(2) var c: texture_cube<f32>;
@group(0) @binding(3) var s: sampler;

@fragment
fn fs(@location(0) uv: vec2f) -> @location(0) vec4f {
  let x = textureSampleBias(t, s, uv, 0.5) + textureSampleLevel(t, s, uv, 1.0) + textureSampleGrad(t, s, uv, uv, uv);
  let y = textureSample(a, s, uv, 2) + textureSample(c, s, vec3f(uv, 1.0));
  let z = textureSample(t, s, uv, vec2i(1, 1)) + textureGather(1, t, s, uv);
  return x + y + z;
}


@group(0) @binding(0) var s: sampler;
@group(0) @binding(1) var t: texture_cube_array<f32>;
@fragment fn fs() -> @location(0) vec4f {
  let v = textureSampleGrad(t, s, vec3(0.0f, 0.0f, 0.0f), vec3(-9, -9, -9), vec3(0.0f, 0.0f, 0.0f), vec3(0.0f, 0.0f, 0.0f));
  return vec4f(0);
}

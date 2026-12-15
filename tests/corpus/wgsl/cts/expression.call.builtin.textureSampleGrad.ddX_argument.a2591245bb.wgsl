
@group(0) @binding(0) var s: sampler;
@group(0) @binding(1) var t: texture_3d<f32>;
@fragment fn fs() -> @location(0) vec4f {
  let v = textureSampleGrad(t, s, vec3(0.0f, 0.0f, 0.0f), vec3(1.0, 1.0, 1.0), vec3(0.0f, 0.0f, 0.0f), vec3(i32(0), i32(0), i32(0)));
  return vec4f(0);
}


@group(0) @binding(0) var s: sampler;
@group(0) @binding(1) var t: texture_2d_array<i32>;
@fragment fn fs() -> @location(0) vec4f {
  let v = textureGather(vec3(4, 4, 4), t, s, vec2(0.0f, 0.0f), 0);
  return vec4f(0);
}

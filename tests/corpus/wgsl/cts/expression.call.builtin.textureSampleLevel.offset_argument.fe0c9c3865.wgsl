
@group(0) @binding(0) var s: sampler;
@group(0) @binding(1) var t: texture_2d<f32>;
@fragment fn fs() -> @location(0) vec4f {
  let v = textureSampleLevel(t, s, vec2(0.0f, 0.0f), 0, vec4(i32(7), i32(7), i32(7), i32(7)));
  return vec4f(0);
}

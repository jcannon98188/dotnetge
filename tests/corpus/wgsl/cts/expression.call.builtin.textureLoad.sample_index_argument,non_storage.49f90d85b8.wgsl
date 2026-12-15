
@group(0) @binding(0) var t: texture_multisampled_2d<f32>;
@fragment fn fs() -> @location(0) vec4f {
  _ = textureLoad(t, vec2(i32(0), i32(0)), vec4(-1.0f, -1.0f, -1.0f, -1.0f));
  return vec4f(0);
}

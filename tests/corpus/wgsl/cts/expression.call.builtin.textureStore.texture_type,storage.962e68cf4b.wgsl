
@group(0) @binding(1) var t: texture_depth_multisampled_2d;
@fragment fn fs() -> @location(0) vec4f {
  textureStore(t, i32(0), vec4(0.0f, 0.0f, 0.0f, 0.0f));
  return vec4f(0);
}

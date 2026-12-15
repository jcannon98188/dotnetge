
@group(0) @binding(0) var t: texture_depth_2d;
@fragment fn fs() -> @location(0) vec4f {
  _ = textureLoad(t, vec2(i32(0), i32(0)), false);
  return vec4f(0);
}


@group(0) @binding(0) var t: texture_2d<i32>;
@fragment fn fs() -> @location(0) vec4f {
  _ = textureLoad(t, vec2(i32(0), i32(0)), false);
  return vec4f(0);
}

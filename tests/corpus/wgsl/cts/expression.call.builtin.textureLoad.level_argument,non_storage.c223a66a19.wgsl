
@group(0) @binding(0) var t: texture_1d<i32>;
@fragment fn fs() -> @location(0) vec4f {
  _ = textureLoad(t, i32(0), true);
  return vec4f(0);
}

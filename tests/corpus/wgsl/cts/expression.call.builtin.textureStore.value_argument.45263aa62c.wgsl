
@group(0) @binding(0) var t: texture_storage_1d<r16snorm, write>;
@fragment fn fs() -> @location(0) vec4f {
  textureStore(t, i32(0), false);
  return vec4f(0);
}

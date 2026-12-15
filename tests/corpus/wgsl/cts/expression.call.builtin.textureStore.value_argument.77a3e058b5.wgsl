
@group(0) @binding(0) var t: texture_storage_1d<rgb10a2uint, write>;
@fragment fn fs() -> @location(0) vec4f {
  textureStore(t, i32(0), true);
  return vec4f(0);
}


@group(0) @binding(0) var t: texture_storage_1d<rgba16uint, write>;
@fragment fn fs() -> @location(0) vec4f {
  textureStore(t, i32(0), vec4(0.0f, 0.0f, 0.0f, 0.0f));
  return vec4f(0);
}


@group(0) @binding(0) var t: texture_storage_1d<r32float, write>;
@fragment fn fs() -> @location(0) vec4f {
  textureStore(t, i32(0), vec4(2.0f, 2.0f, 2.0f, 2.0f));
  return vec4f(0);
}

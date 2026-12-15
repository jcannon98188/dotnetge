
@group(0) @binding(0) var t: texture_storage_2d_array<rgba8sint, write>;
@fragment fn fs() -> @location(0) vec4f {
  textureStore(t, vec2(i32(0), i32(0)), 0, vec4(1.0f, 1.0f, 1.0f, 1.0f));
  return vec4f(0);
}

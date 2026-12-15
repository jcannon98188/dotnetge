
@group(0) @binding(0) var t: texture_storage_2d_array<rgba8unorm, write>;
@fragment fn fs() -> @location(0) vec4f {
  textureStore(t, vec2(i32(0), i32(0)), vec4(i32(-9), i32(-9), i32(-9), i32(-9)), vec4f(0));
  return vec4f(0);
}

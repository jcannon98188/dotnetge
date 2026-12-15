
@group(0) @binding(1) var t: texture_storage_2d<rgba8unorm, write>;
@fragment fn fs() -> @location(0) vec4f {
  textureStore(t, i32(0), vec4(i32(0), i32(0), i32(0), i32(0)));
  return vec4f(0);
}

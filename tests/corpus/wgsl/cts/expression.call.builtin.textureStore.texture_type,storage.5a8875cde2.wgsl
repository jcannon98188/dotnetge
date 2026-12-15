
@group(0) @binding(1) var t: texture_storage_2d<rgba8unorm, write>;
@fragment fn fs() -> @location(0) vec4f {
  textureStore(t, vec3(i32(0), i32(0), i32(0)), vec4(0.0f, 0.0f, 0.0f, 0.0f));
  return vec4f(0);
}

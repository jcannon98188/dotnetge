
@group(0) @binding(1) var t: texture_storage_3d<r32uint, write>;
@fragment fn fs() -> @location(0) vec4f {
  textureStore(t, vec3(i32(0), i32(0), i32(0)), vec4(0.0f, 0.0f, 0.0f, 0.0f));
  return vec4f(0);
}

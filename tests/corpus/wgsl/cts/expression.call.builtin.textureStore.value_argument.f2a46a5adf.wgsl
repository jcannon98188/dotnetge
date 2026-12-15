
@group(0) @binding(0) var t: texture_storage_3d<rg11b10ufloat, write>;
@fragment fn fs() -> @location(0) vec4f {
  textureStore(t, vec3(i32(0), i32(0), i32(0)), vec3(0, 0, 0));
  return vec4f(0);
}

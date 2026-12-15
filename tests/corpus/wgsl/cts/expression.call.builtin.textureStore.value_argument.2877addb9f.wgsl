
@group(0) @binding(0) var t: texture_storage_2d<rg32uint, write>;
@fragment fn fs() -> @location(0) vec4f {
  textureStore(t, vec2(i32(0), i32(0)), vec3(1, 1, 1));
  return vec4f(0);
}


@group(0) @binding(1) var t: texture_storage_2d<rgba8unorm, read>;
@fragment fn fs() -> @location(0) vec4f {
  let v = textureLoad(t, vec3(i32(0), i32(0), i32(0)));
  return vec4f(0);
}


@group(0) @binding(0) var t: texture_2d<i32>;
@fragment fn fs() -> @location(0) vec4f {
  _ = textureLoad(t, vec3(-1.0, -1.0, -1.0), 0);
  return vec4f(0);
}

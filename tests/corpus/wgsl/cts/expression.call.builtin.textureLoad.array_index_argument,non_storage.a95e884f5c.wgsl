
@group(0) @binding(0) var t: texture_2d_array<u32>;
@fragment fn fs() -> @location(0) vec4f {
  _ = textureLoad(t, vec2(i32(0), i32(0)), vec3(1, 1, 1), 0);
  return vec4f(0);
}

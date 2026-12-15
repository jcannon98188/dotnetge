
@group(0) @binding(0) var t: texture_2d<i32>;
@fragment fn fs() -> @location(0) vec4f {
  _ = textureDimensions(t, vec4(1.0f, 1.0f, 1.0f, 1.0f));
  return vec4f(0);
}


@group(0) @binding(0) var t: texture_storage_2d_array<rgba8snorm, write>;
@fragment fn fs() -> @location(0) vec4f {
  let v: vec4<f32> = textureDimensions(t);
  return vec4f(0);
}

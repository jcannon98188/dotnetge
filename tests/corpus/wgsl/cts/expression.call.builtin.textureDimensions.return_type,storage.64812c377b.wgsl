
@group(0) @binding(0) var t: texture_storage_1d<rgba16snorm, write>;
@fragment fn fs() -> @location(0) vec4f {
  let v: bool = textureDimensions(t);
  return vec4f(0);
}

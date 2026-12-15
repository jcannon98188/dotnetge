
@group(0) @binding(1) var t: texture_storage_3d<r32uint, read>;
@fragment fn fs() -> @location(0) vec4f {
  let v = textureDimensions(t);
  return vec4f(0);
}

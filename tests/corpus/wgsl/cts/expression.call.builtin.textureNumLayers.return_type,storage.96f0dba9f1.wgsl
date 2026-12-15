
@group(0) @binding(0) var t: texture_storage_2d_array<rgba16uint, write>;
@fragment fn fs() -> @location(0) vec4f {
  let v: bool = textureNumLayers(t);
  return vec4f(0);
}

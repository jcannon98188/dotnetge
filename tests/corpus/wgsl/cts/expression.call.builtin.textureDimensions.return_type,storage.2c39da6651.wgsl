
@group(0) @binding(0) var t: texture_storage_2d_array<rg16sint, write>;
@fragment fn fs() -> @location(0) vec4f {
  let v: abstract-int = textureDimensions(t);
  return vec4f(0);
}

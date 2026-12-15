
@group(0) @binding(0) var t: texture_storage_2d_array<rg16sint, write>;
@fragment fn fs() -> @location(0) vec4f {
  let v: vec3<abstract-int> = textureNumLayers(t);
  return vec4f(0);
}

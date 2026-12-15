
@group(0) @binding(0) var t: texture_storage_2d_array<bgra8unorm, write>;
@fragment fn fs() -> @location(0) vec4f {
  let v: vec3<abstract-float> = textureNumLayers(t);
  return vec4f(0);
}

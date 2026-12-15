
@group(0) @binding(0) var t: texture_storage_1d<r16unorm, write>;
@fragment fn fs() -> @location(0) vec4f {
  let v: vec3<abstract-float> = textureDimensions(t);
  return vec4f(0);
}

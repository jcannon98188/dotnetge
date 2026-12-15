
@group(0) @binding(0) var t: texture_storage_2d<rgb10a2uint, write>;
@fragment fn fs() -> @location(0) vec4f {
  let v: vec3<abstract-int> = textureDimensions(t);
  return vec4f(0);
}


@group(0) @binding(0) var t: texture_1d<u32>;
@fragment fn fs() -> @location(0) vec4f {
  
  let v: vec3<abstract-float> = textureDimensions(t, 0);
  return vec4f(0);
}

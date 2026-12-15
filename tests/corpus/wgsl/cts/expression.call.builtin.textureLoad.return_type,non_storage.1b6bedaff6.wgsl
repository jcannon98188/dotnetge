
@group(0) @binding(0) var t: texture_1d<f32>;
@fragment fn fs() -> @location(0) vec4f {
  let v: vec3<abstract-float> = textureLoad(t, i32(0), 0);
  return vec4f(0);
}

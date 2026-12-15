
@group(0) @binding(0) var t: texture_multisampled_2d<f32>;
@fragment fn fs() -> @location(0) vec4f {
  let v: vec4<i32> = textureNumSamples(t);
  return vec4f(0);
}

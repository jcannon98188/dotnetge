
@group(0) @binding(0) var t: texture_depth_2d_array;
@fragment fn fs() -> @location(0) vec4f {
  let v: vec4<f32> = textureNumLayers(t);
  return vec4f(0);
}

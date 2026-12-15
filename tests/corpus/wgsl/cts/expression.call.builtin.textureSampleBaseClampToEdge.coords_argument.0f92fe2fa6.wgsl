
@group(0) @binding(0) var s: sampler;
@group(0) @binding(1) var t: texture_2d<f32>;
@fragment fn fs() -> @location(0) vec4f {
  let v = textureSampleBaseClampToEdge(t, s, vec4(-1.0f, -1.0f, -1.0f, -1.0f));
  return vec4f(0);
}

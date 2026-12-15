struct Params {
  scale: f32,
  offset: vec2f,
  color: vec4f,
}

@group(0) @binding(0) var<uniform> params: Params;

@fragment
fn fs() -> @location(0) vec4f {
  return params.color * params.scale + vec4f(params.offset, 0.0, 0.0);
}

struct Out {
  @builtin(frag_depth) depth: f32,
  @location(0) color: vec4f,
}

@fragment
fn fs() -> Out {
  return Out(0.5, vec4f(1.0));
}

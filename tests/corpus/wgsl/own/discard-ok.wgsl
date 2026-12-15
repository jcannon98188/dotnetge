@fragment
fn fs(@location(0) a: f32) -> @location(0) vec4f {
  if (a < 0.0) { discard; }
  return vec4f(a);
}

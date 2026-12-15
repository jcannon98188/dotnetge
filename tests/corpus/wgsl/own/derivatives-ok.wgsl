@fragment
fn fs(@location(0) uv: vec2f) -> @location(0) vec4f {
  let a = dpdx(uv) + dpdy(uv) + fwidth(uv) + dpdxCoarse(uv) + dpdyFine(uv) + fwidthFine(uv);
  return vec4f(a, 0.0, 1.0);
}

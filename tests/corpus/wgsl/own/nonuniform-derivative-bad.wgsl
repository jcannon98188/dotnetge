@fragment fn f(@location(0) v: vec2f) -> @location(0) vec4f {
  if (v.x > 0.0) { return vec4f(dpdx(v), 0.0, 1.0); }
  return vec4f();
}

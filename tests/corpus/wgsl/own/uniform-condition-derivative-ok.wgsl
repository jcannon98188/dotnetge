@group(0) @binding(0) var<storage> a: array<f32>;
@fragment fn f(@location(0) v: vec2f) -> @location(0) vec4f {
  if (a[0] > 0.0) { return vec4f(dpdx(v), 0.0, 1.0); }
  return vec4f();
}

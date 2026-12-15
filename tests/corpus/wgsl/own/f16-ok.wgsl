enable f16;

@group(0) @binding(0) var<uniform> u: vec4<f16>;

@fragment
fn fs() -> @location(0) vec4f {
  let h: f16 = 1.5h;
  return vec4f(u) * f32(h);
}

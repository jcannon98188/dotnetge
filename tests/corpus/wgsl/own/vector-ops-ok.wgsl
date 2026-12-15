fn f(a: vec3f, b: vec3f) -> vec3f {
  let c = cross(a, b);
  let d = dot(a, b);
  let n = normalize(a) * length(b);
  let sw = a.zyx + b.xxx + vec3f(a.xy, b.z);
  var v = a;
  v.x = 1.0;
  v[2] = 4.0;
  return c * d + n + sw + v;
}
fn h(a: vec4<i32>, b: vec4<u32>) -> vec4<bool> { return vec4<bool>(a == vec4i(b) ); }

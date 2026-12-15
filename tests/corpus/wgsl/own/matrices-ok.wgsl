fn f(a: mat4x4f, b: mat4x4f, v: vec4f) -> vec4f {
  let c = a * b;
  let d = a * v;
  let e = v * b;
  let t = transpose(c);
  let det = determinant(a);
  let s = a * 2.0 + b;
  return d + e * det + t[0] + s[1];
}
fn g(a: mat2x3f, b: mat3x2f) -> mat3x3f { return a * b; }

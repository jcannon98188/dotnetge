fn f() {
  let a = mat2x2f(1.0, 2.0, 3.0, 4.0);
  let b = mat2x2f(vec2f(1.0), vec2f(2.0));
  let c = mat3x4<f32>();
  let d = mat4x4f(mat4x4f());
  _ = a; _ = b; _ = c; _ = d;
}

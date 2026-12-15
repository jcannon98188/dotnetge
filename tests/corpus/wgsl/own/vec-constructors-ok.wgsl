fn f() {
  let a = vec2f(1.0);
  let b = vec3f(a, 1.0);
  let c = vec4f(a, a);
  let d = vec4f(b, 1.0);
  let e = vec2<i32>(1, 2);
  let g = vec3<u32>(1u);
  let h = vec4<bool>(true, false, true, false);
  let i = vec2f();
  _ = c; _ = d; _ = e; _ = g; _ = h; _ = i;
}

fn f() -> u32 {
  var a = array<i32, 4>(1, 2, 3, 4);
  a[1] = 5;
  let n = arrayLength(&data);
  let b = array<vec2f, 2>(vec2f(), vec2f(1.0));
  return n + u32(a[0]) + u32(b[1].x);
}
@group(0) @binding(0) var<storage> data: array<f32>;

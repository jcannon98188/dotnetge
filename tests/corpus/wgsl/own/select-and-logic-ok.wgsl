fn f(a: bool, b: bool, x: i32) -> i32 {
  let c = (a && b) || ((!a & b) | (a != b));
  let d = select(1, 2, c);
  let e = select(vec2i(1), vec2i(2), vec2<bool>(a, b));
  return d + e.x + x;
}
fn g(x: vec2f) -> bool { return any(x > vec2f(0.0)) && all(x < vec2f(1.0)); }

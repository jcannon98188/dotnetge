struct Inner { a: f32, b: vec2f }
struct Outer { inner: Inner, items: array<Inner, 3>, m: mat2x2f }

fn f() -> f32 {
  var o: Outer;
  o.inner.a = 1.0;
  o.items[1].b = vec2f(1.0, 2.0);
  o.m[0][1] = 3.0;
  let c = Outer(Inner(1.0, vec2f()), array<Inner, 3>(), mat2x2f());
  return o.inner.a + c.items[0].b.x + o.m[1][1];
}

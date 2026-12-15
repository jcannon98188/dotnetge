fn f(x: f32, y: i32, z: u32, w: bool) {
  let a = i32(x);
  let b = u32(y);
  let c = f32(z);
  let d = bool(y);
  let e = u32(w);
  let g = bitcast<u32>(x);
  let h = bitcast<f32>(z);
  let i = vec2<f32>(vec2<i32>(1, 2));
  _ = a; _ = b; _ = c; _ = d; _ = e; _ = g; _ = h; _ = i;
}

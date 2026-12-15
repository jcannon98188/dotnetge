fn f(a: u32, b: i32) -> u32 {
  let c = a << 2u;
  let d = a >> 1u;
  let e = b >> 1u;
  let g = ~a & 0xffu;
  let h = a | (1u ^ 3u);
  return c + d + u32(e) + g + h;
}

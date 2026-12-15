fn f(v: vec4f, u: u32) -> vec4f {
  let a = pack4x8snorm(v) + pack4x8unorm(v) + pack2x16float(v.xy) + pack2x16snorm(v.xy) + pack2x16unorm(v.xy);
  return unpack4x8snorm(a) + unpack4x8unorm(u) + vec4f(unpack2x16float(u), unpack2x16snorm(u));
}

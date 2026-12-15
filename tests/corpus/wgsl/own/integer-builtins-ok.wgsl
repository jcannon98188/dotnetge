fn f(x: u32, y: i32) -> u32 {
  let a = countOneBits(x) + countLeadingZeros(x) + countTrailingZeros(x) + reverseBits(x);
  let b = extractBits(x, 1u, 2u) + insertBits(x, x, 1u, 2u) + firstLeadingBit(x) + firstTrailingBit(x);
  let c = abs(y) + min(y, 1) + max(y, 2) + clamp(y, 0, 5);
  return a + b + u32(c);
}

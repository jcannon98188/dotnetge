fn f() -> i32 {
  var x = 1;
  x += 2; x -= 1; x *= 3; x /= 2; x %= 5; x &= 7; x |= 8; x ^= 1; x <<= 1u; x >>= 1u;
  x++;
  x--;
  var v = vec2f();
  v += 1.0;
  v *= vec2f(2.0);
  return x;
}

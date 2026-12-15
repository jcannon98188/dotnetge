
struct S1 {
  a : i32,
}
struct S2 {
  a : i32,
  b : array<i32, S2().a + 1>,
}

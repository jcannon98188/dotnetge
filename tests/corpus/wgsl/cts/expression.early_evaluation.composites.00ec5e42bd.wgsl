
struct S {
  x : f32,
  y : f32,
}
const const_1e30 = f32(1e30);
override override_1e30 : f32;
fn foo() -> u32 {
  let let_1e30 = f32(1e30);
  let tmp = mat2x2(vec2(const_1e30), vec2(const_1e30)) * mat2x2(vec2(const_1e30), vec2(let_1e30));
  return 0;
}
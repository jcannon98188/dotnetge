
struct S {
  i : i32,
}

@compute @workgroup_size(1)
fn main() {
  const r = vec4(0, 0, 0, 0)[array<i32, 2>(3, 2)[0]];
  const c: u32 = r;
}

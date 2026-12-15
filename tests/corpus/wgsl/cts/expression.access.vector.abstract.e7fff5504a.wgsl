
struct S {
  i : i32,
}

@compute @workgroup_size(1)
fn main() {
  const r = vec2(0, 0).z;
  const c: u32 = r;
}

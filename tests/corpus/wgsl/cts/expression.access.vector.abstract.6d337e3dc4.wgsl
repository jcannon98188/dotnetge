
struct S {
  i : i32,
}

@compute @workgroup_size(1)
fn main() {
  const r = vec3(0, 0, 0)[0 / 2];
  const c: u32 = r;
}

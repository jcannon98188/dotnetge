
struct S {
  i : i32,
}

@compute @workgroup_size(1)
fn main() {
  const i = 2i; const r = vec3(0.0, 0.0, 0.0)[i];
  const c: u32 = r;
}

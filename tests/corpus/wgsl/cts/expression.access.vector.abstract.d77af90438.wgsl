
struct S {
  i : i32,
}

@compute @workgroup_size(1)
fn main() {
  const r = vec2(0.0, 0.0)[array<i32, 2>()];
  
}

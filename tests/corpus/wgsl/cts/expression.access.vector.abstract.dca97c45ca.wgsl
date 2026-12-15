
struct S {
  i : i32,
}

@compute @workgroup_size(1)
fn main() {
  let i = 1i; const r = vec2(0, 0)[i];
  
}

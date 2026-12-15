
struct S {
  i : i32,
}

@compute @workgroup_size(1)
fn main() {
  let i = 1u; const r = vec4(0, 0, 0, 0)[i];
  
}

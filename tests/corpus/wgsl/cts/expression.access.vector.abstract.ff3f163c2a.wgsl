
struct S {
  i : i32,
}

@compute @workgroup_size(1)
fn main() {
  var i = 1i; const r = vec3(0, 0, 0)[i];
  
}

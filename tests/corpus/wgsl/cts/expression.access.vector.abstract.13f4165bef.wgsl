
struct S {
  i : i32,
}

@compute @workgroup_size(1)
fn main() {
  var i = 3u; const r = vec2(0.0, 0.0)[i];
  
}

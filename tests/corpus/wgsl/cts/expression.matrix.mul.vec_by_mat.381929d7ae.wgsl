

@compute @workgroup_size(1)
fn main() {
  let foo = vec2f() * mat2x3(0,0,0,0,0,0,);
}

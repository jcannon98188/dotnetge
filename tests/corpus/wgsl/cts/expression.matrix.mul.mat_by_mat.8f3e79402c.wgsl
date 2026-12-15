

@compute @workgroup_size(1)
fn main() {
  let foo = mat3x3f() * mat3x4f();
}

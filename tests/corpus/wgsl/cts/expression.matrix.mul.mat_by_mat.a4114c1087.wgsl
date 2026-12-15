

@compute @workgroup_size(1)
fn main() {
  let foo = mat3x4f() * mat4x4f();
}

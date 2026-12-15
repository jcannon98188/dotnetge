
enable f16;
@compute @workgroup_size(1)
fn main() {
  let foo = mat4x4f() * mat3x2h();
}

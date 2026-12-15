
enable f16;
@compute @workgroup_size(1)
fn main() {
  let foo = mat3x2h() * mat4x2h();
}

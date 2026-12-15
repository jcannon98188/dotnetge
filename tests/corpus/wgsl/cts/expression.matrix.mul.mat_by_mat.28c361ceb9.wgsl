
enable f16;
@compute @workgroup_size(1)
fn main() {
  let foo = mat3x2(0,0,0,0,0,0,) * mat4x4h();
}

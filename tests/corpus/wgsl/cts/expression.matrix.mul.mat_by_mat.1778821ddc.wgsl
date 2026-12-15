
enable f16;
@compute @workgroup_size(1)
fn main() {
  let foo = mat3x4(0,0,0,0,0,0,0,0,0,0,0,0,) * mat2x2h();
}

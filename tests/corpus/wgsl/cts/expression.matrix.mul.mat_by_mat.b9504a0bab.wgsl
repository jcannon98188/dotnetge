
enable f16;
@compute @workgroup_size(1)
fn main() {
  let foo = mat4x2f() * mat2x3h();
}

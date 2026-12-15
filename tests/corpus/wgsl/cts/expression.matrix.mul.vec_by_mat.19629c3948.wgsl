
enable f16;
@compute @workgroup_size(1)
fn main() {
  let foo = vec3f() * mat2x4h();
}

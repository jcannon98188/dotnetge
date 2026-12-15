
enable f16;
@compute @workgroup_size(1)
fn main() {
  let foo = mat2x3f() * vec3h();
}

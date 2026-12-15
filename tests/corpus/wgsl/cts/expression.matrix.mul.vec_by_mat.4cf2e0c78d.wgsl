
enable f16;
@compute @workgroup_size(1)
fn main() {
  let foo = vec3h() * mat2x4f();
}

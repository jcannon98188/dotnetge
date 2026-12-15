
enable f16;
@compute @workgroup_size(1)
fn main() {
  let foo = vec4f() * mat2x4h();
}



@compute @workgroup_size(1)
fn main() {
  let foo = mat3x2f() * vec4f();
}

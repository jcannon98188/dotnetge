
@compute @workgroup_size(1)
fn main() {
  const foo = mat3x2(1,1,1,1,1,1,) * mat2x3(1,1,1,1,1,1,);
}

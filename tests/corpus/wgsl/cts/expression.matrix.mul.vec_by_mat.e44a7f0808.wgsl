
enable f16;
@compute @workgroup_size(1)
fn main() {
  let foo = vec4h() * mat2x3(0,0,0,0,0,0,);
}

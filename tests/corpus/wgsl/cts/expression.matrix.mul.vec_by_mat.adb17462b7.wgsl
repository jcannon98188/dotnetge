
enable f16;
@compute @workgroup_size(1)
fn main() {
  let foo = vec2h() * mat4x2(0,0,0,0,0,0,0,0,);
}

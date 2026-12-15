
enable f16;
@compute @workgroup_size(1)
fn main() {
  const foo = mat2x2h(65504,65504,65504,65504,) * vec2h(1);
}

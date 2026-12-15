
const value = 10;

@compute @workgroup_size(1)
fn main() {
  let foo = false && array<bool, value - 2>()[0];
}

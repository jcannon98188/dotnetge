
const thirty_one = 31u;
const zero_i32 = 0i;
const one_f32 = 1.0f;

@compute @workgroup_size(1)
fn main() {
  let foo = true || (1 / zero_i32) == 0;
}

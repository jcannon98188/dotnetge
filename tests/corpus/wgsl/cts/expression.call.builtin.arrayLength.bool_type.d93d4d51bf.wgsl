
@compute @workgroup_size(1)
fn main() {
  var b = true;
  _ = arrayLength(&b);
}
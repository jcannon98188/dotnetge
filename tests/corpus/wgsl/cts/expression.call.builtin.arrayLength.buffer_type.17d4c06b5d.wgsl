
@group(0) @binding(0) var<storage> b : buffer<1024>;
@compute @workgroup_size(1)
fn main() {
  _ = arrayLength(&b);
}
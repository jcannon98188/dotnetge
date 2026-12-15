
var<private> read_write : i32;

@group(0) @binding(0) var<storage, read_write> a: i32;

@compute @workgroup_size(1)
fn main() {
  
}
    
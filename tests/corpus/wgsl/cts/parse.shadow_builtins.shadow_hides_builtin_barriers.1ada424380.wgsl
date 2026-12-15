
var<workgroup> u: u32;



fn sibling() {
  
}

@compute @workgroup_size(1)
fn main() {
  let storageBarrier = 4;
  storageBarrier();
}
    
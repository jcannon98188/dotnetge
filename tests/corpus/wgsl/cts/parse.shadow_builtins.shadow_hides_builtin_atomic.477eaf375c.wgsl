
var<workgroup> a: atomic<i32>;

var<private> atomicSub : i32;

fn sibling() {
  
}

@compute @workgroup_size(1)
fn main() {
  
  _ = atomicSub(&a, 1);
}
    
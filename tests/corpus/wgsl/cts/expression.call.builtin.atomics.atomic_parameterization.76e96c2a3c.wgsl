
var<workgroup> a : atomic<u32>;

fn foo() {
  
  atomicLoad(&a);
}

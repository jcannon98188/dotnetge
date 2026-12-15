
var<workgroup> a : atomic<u32>;
fn foo() {
  atomicAnd(&a, 1);
}


var<workgroup> a : atomic<i32>;
fn foo() {
  atomicMax(&a, 1f);
}


var<workgroup> a : atomic<i32>;
fn foo() {
  atomicAnd(&a, 1);
}


var<workgroup> a : atomic<i32>;
fn foo() {
  atomicOr(&a,1);
}

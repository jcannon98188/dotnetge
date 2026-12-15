
var<workgroup> a : atomic<u32>;
fn foo() {
  atomicAdd(&a, 1i);
}


var<workgroup> a : atomic<u32>;
fn foo() {
  let tmp : u32 = atomicAdd(&a,1);
}

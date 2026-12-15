
var<workgroup> a : atomic<i32>;
fn foo() {
  let tmp : u32 = atomicAdd(&a,1);
}

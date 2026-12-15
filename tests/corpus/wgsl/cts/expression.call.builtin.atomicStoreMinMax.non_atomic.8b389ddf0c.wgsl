
enable atomic_vec2u_min_max;
@group(0) @binding(0) var<storage, read_write> a : vec2u;
fn foo() {
  atomicStoreMin(&a, vec2u(1, 1));
}

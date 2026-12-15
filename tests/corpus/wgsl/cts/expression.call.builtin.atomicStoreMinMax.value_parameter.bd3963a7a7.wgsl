
enable atomic_vec2u_min_max;
@group(0) @binding(0) var<storage, read_write> a : atomic<vec2u>;
fn foo() {
  atomicStoreMin(&a, 1u);
}

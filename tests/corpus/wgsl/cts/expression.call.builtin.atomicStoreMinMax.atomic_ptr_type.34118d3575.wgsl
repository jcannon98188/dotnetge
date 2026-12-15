
enable atomic_vec2u_min_max;
@group(0) @binding(0) var<storage, read_write> a : atomic<vec4u>;
fn foo() {
  atomicStoreMin(&a, vec4u ( 1) );
}


enable atomic_vec2u_min_max;

fn foo(p : ptr<private, atomic<vec2u>>) {
  
  atomicStoreMax(p, vec2u(1, 1));
}

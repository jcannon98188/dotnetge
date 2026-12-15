
enable atomic_vec2u_min_max;
@group(0) @binding(0) var<storage, read_write> a : atomic<vec2u>;

@vertex fn vmain() -> @builtin(position) vec4<f32> {
  atomicStoreMax(&a, vec2u(1, 1));
  return vec4<f32>();
}
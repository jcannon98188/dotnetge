var<workgroup> counter: atomic<u32>;
@group(0) @binding(0) var<storage, read_write> total: atomic<i32>;

@compute @workgroup_size(32)
fn main(@builtin(local_invocation_index) i: u32) {
  atomicAdd(&counter, 1u);
  workgroupBarrier();
  let v = atomicLoad(&counter);
  atomicMax(&total, i32(v));
  atomicStore(&counter, 0u);
  let old = atomicExchange(&counter, 5u);
  let r = atomicCompareExchangeWeak(&counter, 5u, 6u);
  _ = old;
  _ = r.exchanged;
}

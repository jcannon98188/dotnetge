override size = 64u;
var<workgroup> a: array<u32, size>;
@compute @workgroup_size(size) fn main(@builtin(local_invocation_index) i: u32) {
  a[i] = i;
  workgroupBarrier();
  _ = a[(i + 1u) % size];
}

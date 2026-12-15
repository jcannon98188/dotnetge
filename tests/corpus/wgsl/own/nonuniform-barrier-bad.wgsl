@compute @workgroup_size(1)
fn f(@builtin(local_invocation_index) i: u32) {
  if (i == 0u) { workgroupBarrier(); }
}

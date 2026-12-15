
enable subgroups;
fn foo() {
  if quadSwapDiagonal(0) == 0 {
    workgroupBarrier();
  }
}
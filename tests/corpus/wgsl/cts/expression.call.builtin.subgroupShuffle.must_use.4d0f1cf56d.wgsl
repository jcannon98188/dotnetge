
enable subgroups;
@compute @workgroup_size(16)
fn main() {
  _ = subgroupShuffleXor(0, 0);
}

enable subgroups;
@compute @workgroup_size(16)
fn main() {
  let x = subgroupShuffle(0, 0);
}
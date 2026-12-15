
enable subgroups;

@compute @workgroup_size(1)
fn main() {
  let res : bool = subgroupShuffle(false, 0);
}
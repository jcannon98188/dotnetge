
enable subgroups;
@compute @workgroup_size(16)
fn main() {
  subgroupBroadcastFirst(0);
}
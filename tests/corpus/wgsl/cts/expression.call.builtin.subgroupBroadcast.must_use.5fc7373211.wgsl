
enable subgroups;
@compute @workgroup_size(16)
fn main() {
  subgroupBroadcast(0, 0);
}
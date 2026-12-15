
enable subgroups;
@compute @workgroup_size(16)
fn main() {
  const x = quadBroadcast(0, 0);
}
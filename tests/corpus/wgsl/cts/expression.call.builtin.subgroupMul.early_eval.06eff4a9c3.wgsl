
enable subgroups;
@compute @workgroup_size(16)
fn main() {
  const x = subgroupExclusiveMul(0);
}
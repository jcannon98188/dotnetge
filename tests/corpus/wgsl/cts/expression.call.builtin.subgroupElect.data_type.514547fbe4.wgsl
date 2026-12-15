
enable subgroups;

@compute @workgroup_size(1)
fn main() {
  _ = subgroupElect(vec3(0, 0, 0));
}
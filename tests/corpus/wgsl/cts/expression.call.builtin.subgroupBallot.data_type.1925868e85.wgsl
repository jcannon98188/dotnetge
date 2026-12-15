
enable subgroups;

@compute @workgroup_size(1)
fn main() {
  _ = subgroupBallot(vec3(0.0, 0.0, 0.0));
}
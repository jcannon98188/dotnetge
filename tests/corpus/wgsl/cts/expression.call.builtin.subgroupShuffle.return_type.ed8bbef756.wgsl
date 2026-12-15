
enable subgroups;

@compute @workgroup_size(1)
fn main() {
  let res : vec4<bool> = subgroupShuffleXor(vec3(0, 0, 0), 0);
}

enable subgroups;

@compute @workgroup_size(1)
fn main() {
  let res : vec2<f32> = subgroupInclusiveMul(vec4(false, false, false, false));
}
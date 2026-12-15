@compute @workgroup_size(8, 4, 2)
fn main(@builtin(global_invocation_id) gid: vec3u, @builtin(local_invocation_index) li: u32, @builtin(workgroup_id) wg: vec3u, @builtin(num_workgroups) n: vec3u, @builtin(local_invocation_id) l: vec3u) {
  let a = gid.x + li + wg.y + n.z + l.x;
  _ = a;
}

var<workgroup> tile: array<array<f32, 8>, 8>;
var<workgroup> flag: u32;

@compute @workgroup_size(8, 8)
fn main(@builtin(local_invocation_id) l: vec3u) {
  tile[l.y][l.x] = f32(l.x);
  workgroupBarrier();
  storageBarrier();
  textureBarrier();
  if (l.x == 0u && l.y == 0u) { flag = 1u; }
  workgroupBarrier();
  _ = tile[0][0] + f32(flag);
}

struct Data {
  count: u32,
  values: array<f32>,
}

@group(0) @binding(0) var<storage, read_write> data: Data;

@compute @workgroup_size(64)
fn main(@builtin(global_invocation_id) id: vec3u) {
  if (id.x < data.count) {
    data.values[id.x] = data.values[id.x] * 2.0;
  }
}

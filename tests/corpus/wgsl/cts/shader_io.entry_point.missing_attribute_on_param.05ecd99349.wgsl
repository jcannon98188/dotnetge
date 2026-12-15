
@vertex
fn vert_main(@location(0) a : f32,
             @location(1)  b : f32,
@             location(2) c : f32) -> @builtin(position) vec4<f32> {
  return vec4<f32>();
}

@fragment
fn frag_main(@location(0)  a : f32,
              b : f32,
@             location(2)  c : f32) {
}

@compute @workgroup_size(1)
fn comp_main(@builtin(global_invocation_id) a : vec3<u32>,
             @builtin(workgroup_id)                   b : vec3<u32>,
             @builtin(local_invocation_id)  c : vec3<u32>) {
}

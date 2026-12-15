
struct VertexInputs {
  @location(0) a : f32,
  @location(1)  b : f32,
@  location(2) c : f32,
};
struct FragmentInputs {
  @location(0)  a : f32,
  @location(1) b : f32,
@  location(2)  c : f32,
};
struct ComputeInputs {
  @builtin(global_invocation_id) a : vec3<u32>,
                     b : vec3<u32>,
  @builtin(local_invocation_id)  c : vec3<u32>,
};

@vertex
fn vert_main(inputs : VertexInputs) -> @builtin(position) vec4<f32> {
  return vec4<f32>();
}

@fragment
fn frag_main(inputs : FragmentInputs) {
}

@compute @workgroup_size(1)
fn comp_main(inputs : ComputeInputs) {
}

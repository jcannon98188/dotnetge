
struct VertexOutputs {
  @location(0)       a : f32,
  @location(1)        b : f32,
  @builtin(position) c : vec4<f32>,
};
struct FragmentOutputs {
  @location(0)  a : f32,
  @location(1) b : f32,
@  location(2)  c : f32,
};

@vertex
fn vert_main() -> VertexOutputs {
  return VertexOutputs();
}

@fragment
fn frag_main() -> FragmentOutputs {
  return FragmentOutputs();
}

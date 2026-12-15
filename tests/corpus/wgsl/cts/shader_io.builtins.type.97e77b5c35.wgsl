struct S {
  @builtin(vertex_index) value : i32,
};

@vertex
    fn main(in : S) -> @builtin(position) vec4<f32> {
      return vec4<f32>();
    }
  
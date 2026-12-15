struct S {
  @builtin(num_workgroups) value : array<f32,8>,
};

@compute @workgroup_size(1)
    fn main(in : S)  {
      
    }
  
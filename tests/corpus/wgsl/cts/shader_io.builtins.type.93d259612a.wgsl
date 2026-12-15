struct S {
  @builtin(num_workgroups) value : vec2<u32>,
};

@compute @workgroup_size(1)
    fn main(in : S)  {
      
    }
  
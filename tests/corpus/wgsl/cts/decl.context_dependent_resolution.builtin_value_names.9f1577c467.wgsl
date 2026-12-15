
    var<private> global_invocation_id : u32 = 0;
    
  @compute @workgroup_size(1)
  fn main(@builtin(global_invocation_id) id : vec3u) { }
    fn use_var() -> u32 {
      return global_invocation_id;
    }
    
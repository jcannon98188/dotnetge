override yxz : u32 = 0;
fn foo() {
      var x : vec4f;
      _ = x.yxz;
    }
    fn use_var() -> u32 {
      return yxz;
    }
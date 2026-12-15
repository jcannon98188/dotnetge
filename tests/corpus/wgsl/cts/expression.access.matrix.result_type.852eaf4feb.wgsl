
    @group(0) @binding(0) var<storage> x : mat2x4<f32>;
    fn foo() {
      
      let tmp1 : vec4<f32> = x[0];
      let tmp2 : vec4<f32> = x[1];
    }
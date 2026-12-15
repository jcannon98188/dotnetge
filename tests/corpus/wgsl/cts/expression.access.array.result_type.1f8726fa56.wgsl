enable f16;
    @group(0) @binding(0) var<storage> x : array<vec2<f16>>;
    fn foo() {
      
      let tmp1 : vec2<f16> = x[0];
      let tmp2 : vec2<f16> = x[1];
      let tmp3 : vec2<f16> = x[2];
    }
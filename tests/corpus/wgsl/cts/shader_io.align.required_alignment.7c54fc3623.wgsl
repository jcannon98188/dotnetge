enable f16;
struct MyStruct {
      @align(8) a: vec4<f16>,
    }

    @group(0) @binding(0)
    var<uniform> a : MyStruct;
    fn foo() {
      
    }
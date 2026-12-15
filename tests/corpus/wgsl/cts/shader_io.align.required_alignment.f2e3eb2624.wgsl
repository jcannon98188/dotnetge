enable f16;
struct MyStruct {
      @align(1) a: mat4x4<f16>,
    }

    @group(0) @binding(0)
    var<storage, read_write> a : MyStruct;
    fn foo() {
      
    }
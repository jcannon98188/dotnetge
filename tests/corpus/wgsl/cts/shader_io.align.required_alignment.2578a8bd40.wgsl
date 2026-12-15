struct MyStruct {
      @align(4) a: f32,
    }

    @group(0) @binding(0)
    var<uniform> a : MyStruct;
    fn foo() {
      
    }
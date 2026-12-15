struct MyStruct {
      @align(1) a: array<u32>,
    }

    @group(0) @binding(0)
    var<storage, read_write> a : MyStruct;
    fn foo() {
      
    }
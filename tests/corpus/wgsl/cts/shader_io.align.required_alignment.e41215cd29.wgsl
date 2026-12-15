struct S {
        a: mat4x2<f32>,          // Align 8
        b: array<vec2<i32>, 2>,  // Storage align 8, uniform 16
      }
      struct MyStruct {
      @align(1) a: S,
    }

    
    fn foo() {
      var<function> a : MyStruct;
    }
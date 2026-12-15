
      struct S { a : u32 }
      fn foo() {
        var a : bool;
        let b : ptr<function, bool> = &a;
      }
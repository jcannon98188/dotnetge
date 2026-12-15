
    enable f16;
    struct S {
      x : f16
    }
    fn foo() {
      let v : S = S();
      let tmp : f16 = v.x;
    }
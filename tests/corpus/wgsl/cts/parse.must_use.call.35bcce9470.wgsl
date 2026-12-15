
    @group(0) @binding(0) var<storage, read_write> storage_var : f32;
    var<private> private_var : f32;

    fn baz(param : f32) { }

    @must_use fn bar() -> f32 { return 0; }

    fn foo()  {
      private_var = bar();
    }
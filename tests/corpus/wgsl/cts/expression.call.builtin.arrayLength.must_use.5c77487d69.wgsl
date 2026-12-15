
    @group(0) @binding(0) var<storage> v : array<u32>;
    fn foo() {
      _ = arrayLength(&v);
    }
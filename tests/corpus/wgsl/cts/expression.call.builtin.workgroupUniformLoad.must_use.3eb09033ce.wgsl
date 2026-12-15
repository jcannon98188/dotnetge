
    var<workgroup> v : u32;
    fn foo() {
      _ = workgroupUniformLoad(&v);
    }
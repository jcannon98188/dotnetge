
override array_size = 10u;
var<workgroup> wgvar : array<u32, array_size>;

fn foo() {
  _ = workgroupUniformLoad(&wgvar)[0];
}
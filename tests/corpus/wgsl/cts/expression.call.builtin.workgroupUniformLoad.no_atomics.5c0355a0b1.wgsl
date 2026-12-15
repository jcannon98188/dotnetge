
struct AtomicStruct {
  a : atomic<u32>
}

var<workgroup> wgvar : bool;

fn bar() -> bool {
  return true;
}

fn foo() {
  _ = workgroupUniformLoad(&wgvar);
}

enable subgroups;
fn foo() {
  _ = subgroupInclusiveMul(0);
}


@compute @workgroup_size(1)
fn main() {
  foo();
}

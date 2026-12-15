
enable subgroups;
fn foo() {
  _ = subgroupBroadcastFirst(0);
}


@vertex
fn main() -> @builtin(position) vec4f {
  foo();
  return vec4f();
}

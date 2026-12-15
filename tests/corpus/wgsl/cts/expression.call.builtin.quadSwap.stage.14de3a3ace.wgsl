
enable subgroups;
fn foo() {
  _ = quadSwapY(0);
}


@vertex
fn main() -> @builtin(position) vec4f {
  foo();
  return vec4f();
}

fn a() -> i32 { return b() + 1; }
fn b() -> i32 { return c() + 1; }
fn c() -> i32 { return 1; }
@compute @workgroup_size(1) fn main() { _ = a(); }

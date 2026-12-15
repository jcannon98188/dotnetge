override a: i32 = 1;
override b = a + 1;
@compute @workgroup_size(1) fn main() { _ = b; }

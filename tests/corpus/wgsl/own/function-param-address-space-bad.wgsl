fn f(a: ptr<private, i32>) {}
@compute @workgroup_size(1) fn main() { var x = 1; f(&x); }

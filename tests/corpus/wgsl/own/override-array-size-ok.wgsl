override n: u32 = 8;
var<workgroup> w: array<f32, n>;
@compute @workgroup_size(1) fn main() { w[0] = 1.0; }

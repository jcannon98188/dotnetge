const big = 1e30;
const small = 0x7fffffff;
const mixed = 1 + 2.5;
var<private> p: f32 = 1;
var<private> q: u32 = 1 + 2;
const r = 3 / 2;
const s = 3.0 / 2;

@compute @workgroup_size(1)
fn main() { _ = big; _ = small; _ = mixed; _ = p; _ = q; _ = r; _ = s; }

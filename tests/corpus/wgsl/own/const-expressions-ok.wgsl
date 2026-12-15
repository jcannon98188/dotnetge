const a = 4;
const b = a * 2 + 1;
const c: f32 = 1.5;
const d = vec3f(c, c, c) * 2.0;
const arr = array(1, 2, 3, 4);
const n = arr[2] + b;
const_assert n == 12;
const e = dot(vec2f(1, 2), vec2f(3, 4));
const f = select(1, 2, true);

@compute @workgroup_size(n)
fn main() { _ = d; _ = e; _ = f; }

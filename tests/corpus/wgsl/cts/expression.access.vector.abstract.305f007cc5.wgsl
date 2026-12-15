
struct S {
  i : i32,
}

@compute @workgroup_size(1)
fn main() {
  const r = vec2(0.0, 0.0).xyzw;
  const c: vec4<u32> = r;
}

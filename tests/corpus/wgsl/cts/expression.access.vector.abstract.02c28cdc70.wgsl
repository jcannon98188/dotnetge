
struct S {
  i : i32,
}

@compute @workgroup_size(1)
fn main() {
  const r = vec3(0, 0, 0).xy;
  const c: vec2<u32> = r;
}

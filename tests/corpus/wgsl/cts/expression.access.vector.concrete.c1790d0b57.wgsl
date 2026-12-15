

alias T = i32;

struct S {
  i : i32,
}

@compute @workgroup_size(1)

fn main() {
  const v = vec4<T>();
  let r : T = v[true];
}

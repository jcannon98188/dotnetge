

alias T = i32;

struct S {
  i : i32,
}

@compute @workgroup_size(1)

fn main() {
  const v = vec2<T>();
  const i = 2; let r : T = v[i];
}

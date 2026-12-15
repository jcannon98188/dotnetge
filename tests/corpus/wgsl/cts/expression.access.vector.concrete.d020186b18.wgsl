

alias T = i32;

struct S {
  i : i32,
}

@compute @workgroup_size(1)

fn main() {
  F(vec3<T>());
}

fn F(v : vec3<T>) {
  const i = 0; let r : T = v[i];
}

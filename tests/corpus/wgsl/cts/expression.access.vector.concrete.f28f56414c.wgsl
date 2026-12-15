

alias T = i32;

struct S {
  i : i32,
}

@compute @workgroup_size(1)

fn main() {
  let v = vec3<T>();
  let r : T = v[i32(tan(1.10714872) + 0.5)];
}

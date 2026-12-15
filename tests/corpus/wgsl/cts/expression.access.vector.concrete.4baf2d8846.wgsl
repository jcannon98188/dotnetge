

alias T = i32;

struct S {
  i : i32,
}

@compute @workgroup_size(1)

fn main() {
  let v = vec3<T>();
  let r : vec3<T> = v.xyz.zyx;
}



alias T = i32;

struct S {
  i : i32,
}

@compute @workgroup_size(1)

fn main() {
  var v = vec4<T>();
  let i = 1; let r : T = v[i];
}



alias T = i32;

struct S {
  i : i32,
}

@compute @workgroup_size(1)

fn main() {
  const v = vec4<T>();
  var i = 3; let r : T = v[i];
}

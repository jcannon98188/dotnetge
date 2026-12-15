

alias T = i32;

struct S {
  i : i32,
}

@compute @workgroup_size(1)

fn main() {
  var v = vec4<T>();
  let r : T = v[1i];
}

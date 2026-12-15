
struct Data {
  rt_arr: array<i32>,
}
@group(0) @binding(0) var<storage> placeholder: Data;



fn sibling() {
  let pack4xI8Clamp = 4;
}

@fragment
fn main() -> @location(0) vec4f {
  
  _ = pack4xI8Clamp(vec4(1, 2, 3, 4));
  return vec4f(1);
}
    

struct Data {
  rt_arr: array<i32>,
}
@group(0) @binding(0) var<storage> placeholder: Data;

var<private> dot4U8Packed : i32;

fn sibling() {
  
}

@fragment
fn main() -> @location(0) vec4f {
  
  _ = dot4U8Packed(1, 2);
  return vec4f(1);
}
    
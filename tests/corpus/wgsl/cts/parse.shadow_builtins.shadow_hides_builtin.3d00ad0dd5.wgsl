
struct Data {
  rt_arr: array<i32>,
}
@group(0) @binding(0) var<storage> placeholder: Data;

var<private> abs : i32;

fn sibling() {
  
}

@fragment
fn main() -> @location(0) vec4f {
  
  _ = abs(1);
  return vec4f(1);
}
    
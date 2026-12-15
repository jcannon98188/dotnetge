
struct Data {
  rt_arr: array<i32>,
}
@group(0) @binding(0) var<storage> placeholder: Data;



fn sibling() {
  
}

@fragment
fn main() -> @location(0) vec4f {
  
  _ = pow(1, 2);
  return vec4f(1);
}
    
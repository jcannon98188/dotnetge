
struct Data {
  rt_arr: array<i32>,
}
@group(0) @binding(0) var<storage> placeholder: Data;



fn sibling() {
  
}

@fragment
fn main() -> @location(0) vec4f {
  
  _ = refract(vec2(1, 1), vec2(2, 2), 3);
  return vec4f(1);
}
    
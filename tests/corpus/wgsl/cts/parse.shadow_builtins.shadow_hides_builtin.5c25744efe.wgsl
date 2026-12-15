
struct Data {
  rt_arr: array<i32>,
}
@group(0) @binding(0) var<storage> placeholder: Data;

var<private> mat3x2 : i32;

fn sibling() {
  
}

@fragment
fn main() -> @location(0) vec4f {
  
  _ = mat3x2<f32>(1, 2, 3, 4, 5, 6);
  return vec4f(1);
}
    
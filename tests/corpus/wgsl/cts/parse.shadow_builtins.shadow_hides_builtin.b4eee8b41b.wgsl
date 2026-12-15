
struct Data {
  rt_arr: array<i32>,
}
@group(0) @binding(0) var<storage> placeholder: Data;



fn sibling() {
  
}

@fragment
fn main() -> @location(0) vec4f {
  let mat3x3 = 4;
  _ = mat3x3<f32>(1, 2, 3, 4, 5, 6, 7, 8, 9);
  return vec4f(1);
}
    
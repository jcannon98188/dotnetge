
struct Data {
  rt_arr: array<i32>,
}
@group(0) @binding(0) var<storage> placeholder: Data;



fn sibling() {
  let pack2x16snorm = 4;
}

@fragment
fn main() -> @location(0) vec4f {
  
  _ = pack2x16snorm(vec2(1, 2));
  return vec4f(1);
}
    
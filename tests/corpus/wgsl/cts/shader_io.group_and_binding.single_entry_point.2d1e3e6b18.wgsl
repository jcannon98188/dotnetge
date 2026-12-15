

@group(0) @binding(3) var resource_a : texture_external;

@group(0) @binding(0) var resource_b : texture_3d<i32>;


fn use_a() { _ = resource_a; }
fn use_b() { _ = resource_b; }
@compute @workgroup_size(1)
fn main() {
  use_a(); use_b();
}



@group(3) @binding(3) var<storage> resource_a : array<vec4<f32>, 16>;

@group(3) @binding(0) var<uniform> resource_b : array<vec4<f32>, 16>;


fn use_a() { _ = resource_a; }
fn use_b() { _ = resource_b; }
@fragment
fn main() {
  use_a(); use_b();
}

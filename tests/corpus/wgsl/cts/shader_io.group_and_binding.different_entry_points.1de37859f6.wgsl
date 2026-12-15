

@group(0) @binding(0) var resource_a : texture_external;

@group(0) @binding(0) var<uniform> resource_b : array<vec4<f32>, 16>;


@compute @workgroup_size(1)
fn main_a() {
  _ = resource_a;
}
@fragment
fn main_b() {
  _ = resource_b;
}

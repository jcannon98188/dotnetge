

@group(0) @binding(0) var<storage> resource_a : array<vec4<f32>, 16>;

@group(0) @binding(0) var resource_b : texture_storage_1d<rgba8unorm, write>;


@compute @workgroup_size(1)
fn main() {
  _ = resource_a; _ = resource_b;
}

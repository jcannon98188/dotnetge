@group(0) @binding(0) var shadow: texture_depth_2d;
@group(0) @binding(1) var cmp: sampler_comparison;

@fragment
fn fs(@location(0) uv: vec2f) -> @location(0) f32 {
  return textureSampleCompare(shadow, cmp, uv, 0.5);
}

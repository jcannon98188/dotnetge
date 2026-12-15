@group(0) @binding(0) var t2: texture_2d<f32>;
@group(0) @binding(1) var t3: texture_3d<f32>;
@group(0) @binding(2) var tc: texture_cube<f32>;
@group(0) @binding(3) var ta: texture_2d_array<f32>;

@compute @workgroup_size(1)
fn main() {
  let a = textureDimensions(t2);
  let b = textureDimensions(t3);
  let c = textureDimensions(tc);
  let d = textureDimensions(ta, 0);
  let n = textureNumLevels(t2) + textureNumLayers(ta);
  _ = a; _ = b; _ = c; _ = d; _ = n;
}

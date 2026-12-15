
@group(0) @binding(0) var s: sampler;
@group(0) @binding(1) var t: texture_2d<u32>;
@group(0) @binding(2) var<uniform> u: u32;

@fragment fn fs() -> @location(0) vec4f {
  const c = 1;
  let l = 1;
  let v = textureGather(u32(c), t, s, vec2(0.0f, 0.0f), vec2(i32(0), i32(0)));
  return vec4f(0);
}

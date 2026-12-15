struct V {
  @builtin(position) pos: vec4f,
  @location(0) @interpolate(flat) id: u32,
  @location(1) @interpolate(linear, centroid) c: vec3f,
  @location(2) @interpolate(perspective, sample) s: f32,
  @location(3) @interpolate(perspective) p: vec2f,
}

@vertex fn vs() -> V { return V(vec4f(), 0u, vec3f(), 0.0, vec2f()); }
@fragment fn fs(v: V, @builtin(front_facing) ff: bool, @builtin(sample_index) si: u32, @builtin(sample_mask) sm: u32) -> @location(0) vec4f { _ = ff; _ = si; _ = sm; return vec4f(v.c, 1.0); }

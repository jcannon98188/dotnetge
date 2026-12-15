enable clip_distances;
@vertex
    fn main(@builtin(clip_distances) value : array<f32,3>) -> @builtin(position) vec4<f32> {
      return vec4<f32>();
    }
  
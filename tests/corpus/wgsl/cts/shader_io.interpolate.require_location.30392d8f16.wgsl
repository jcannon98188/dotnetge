struct S {
  @location(0)@interpolate(flat, either) value : vec4<f32>,
  @builtin(position) position : vec4<f32>,
};

@vertex
    fn main() -> S {
      return S();
    }
  
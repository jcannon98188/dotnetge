struct S {
  @location(0) value : f32,
};

@fragment
    fn main() -> S {
      return S();
    }
  
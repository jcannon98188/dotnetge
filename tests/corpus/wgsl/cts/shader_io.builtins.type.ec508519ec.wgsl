struct S {
  @builtin(frag_depth) value : array<f32,4>,
};

@fragment
    fn main() -> S {
      return S();
    }
  
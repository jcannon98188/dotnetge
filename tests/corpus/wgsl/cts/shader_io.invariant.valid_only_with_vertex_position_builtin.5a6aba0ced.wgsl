struct S {
  @builtin(frag_depth) @invariant value : f32,
};

@fragment
    fn main() -> S {
      return S();
    }
  
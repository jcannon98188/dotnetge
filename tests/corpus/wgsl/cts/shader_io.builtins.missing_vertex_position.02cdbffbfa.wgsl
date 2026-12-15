
    struct S {
      @builtin(position) value : vec4<f32>
    };

    @vertex
    fn main() -> S {
      return S();
    }
    
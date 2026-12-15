
    struct Inner {
      @builtin(frag_depth) value : f32
    };
    struct Outer {
      inner : Inner
    };@fragment
    fn main() ->  Outer {
      return Outer();
    }
  
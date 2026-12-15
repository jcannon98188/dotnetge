struct Inner {
               @location(0) value : f32,
             }
             struct Outer {
               inner : Inner,
             }
             @vertex
    fn main() ->  Outer {
      return Outer();
    }
  
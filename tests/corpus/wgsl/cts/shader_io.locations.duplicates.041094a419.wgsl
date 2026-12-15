
    struct S1 {
      @location(3) a : f32,
      @location(4) b : f32,
    };
    struct S2 {
      @location(0) a : f32,
      @location(6) b : f32,
    };
    struct R {
      @location(1) a : f32,
      @location(2) b : f32,
    };
    @fragment
    fn main(@location(1) p1 : f32,
            @location(0) p2 : f32,
            s1 : S1,
            s2 : S2,
            ) -> R {
      return R();
    }
    
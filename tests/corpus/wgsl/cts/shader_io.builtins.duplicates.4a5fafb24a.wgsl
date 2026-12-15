
    struct S1 {
      @builtin(sample_mask) a : u32,
      @builtin(sample_mask) b : u32,
    };
    struct S2 {
      @location(5) @interpolate(flat, either) a : u32,
      @location(6) @interpolate(flat, either) b : u32,
    };
    struct R {
      @location(1) @interpolate(flat, either) a : u32,
      @location(2) @interpolate(flat, either) b : u32,
    };
    @fragment
    fn main(@location(1) @interpolate(flat, either) p1 : u32,
            @location(2) @interpolate(flat, either) p2 : u32,
            s1 : S1,
            s2 : S2,
            ) -> R {
      return R();
    }
    
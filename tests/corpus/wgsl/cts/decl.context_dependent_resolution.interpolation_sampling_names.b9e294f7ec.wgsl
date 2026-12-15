
    override sample : u32 = 0;
    @fragment fn main(@location(0) @interpolate(perspective, sample) x : f32) { }
    fn use_var() -> u32 {
      return sample;
    }
    

    const location : u32 = 0;
    @fragment fn main(@location(0) x : f32) { }
    fn use_var() -> u32 {
      return location;
    }
    
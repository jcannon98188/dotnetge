
    override first : u32 = 0;
    @fragment fn main(@location(0) @interpolate(flat, first) x : u32) { }
    fn use_var() -> u32 {
      return first;
    }
    
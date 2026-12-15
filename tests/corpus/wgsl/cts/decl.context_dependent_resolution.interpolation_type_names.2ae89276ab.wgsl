
    var<private> perspective : u32 = 0;
    @fragment fn main(@location(0) @interpolate(perspective) x : f32) { }
    fn use_var() -> u32 {
      return perspective;
    }
    
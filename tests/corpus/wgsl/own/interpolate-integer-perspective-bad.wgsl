struct V { @builtin(position) p: vec4f, @location(0) @interpolate(perspective) a: u32 }
@vertex fn f() -> V { return V(); }

struct O { @location(0) a: vec4f, @location(0) b: vec4f }
@fragment fn f() -> O { return O(); }

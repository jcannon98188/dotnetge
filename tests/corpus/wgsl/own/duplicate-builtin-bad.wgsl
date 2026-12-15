struct O { @builtin(position) a: vec4f, @builtin(position) b: vec4f }
@vertex fn f() -> O { return O(); }

fn f(v: vec4f) -> vec4f { return select(v, -v, v < vec4f(0.0)); }

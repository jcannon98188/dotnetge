fn f(x: i32) { _ = x; _ = x + 1; _ = vec2f(); }
@group(0) @binding(0) var<uniform> u: vec4f;
@fragment fn fs() -> @location(0) vec4f { _ = u; return vec4f(); }

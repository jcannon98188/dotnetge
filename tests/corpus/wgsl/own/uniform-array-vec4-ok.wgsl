@group(0) @binding(0) var<uniform> lights: array<vec4f, 16>;
@fragment fn fs() -> @location(0) vec4f { return lights[3]; }

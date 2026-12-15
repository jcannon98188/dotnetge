@vertex fn a() -> @builtin(position) vec4f { return vec4f(); }
@fragment fn b() -> @location(0) vec4f { return vec4f(); }
@compute @workgroup_size(1) fn c() {}
@compute @workgroup_size(2, 2) fn d() {}

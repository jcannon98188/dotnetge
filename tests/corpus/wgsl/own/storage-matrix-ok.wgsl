struct M { m: mat3x3f, v: array<vec3f, 2> }
@group(1) @binding(2) var<storage, read> s: M;
@compute @workgroup_size(1) fn main() { _ = s.m[1] + s.v[1]; }

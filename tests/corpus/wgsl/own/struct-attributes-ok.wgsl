struct S {
  @size(16) a: f32,
  @align(16) b: f32,
  c: vec3f,
}
@group(0) @binding(0) var<uniform> u: S;
@fragment fn fs() -> @location(0) f32 { return u.a + u.b + u.c.x; }

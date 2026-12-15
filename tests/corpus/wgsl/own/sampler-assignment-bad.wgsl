@group(0) @binding(0) var a: sampler;
@group(0) @binding(1) var b: sampler;
fn f() { a = b; }

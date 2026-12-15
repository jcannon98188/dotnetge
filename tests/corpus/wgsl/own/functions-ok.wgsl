fn add(a: i32, b: i32) -> i32 { return a + b; }
fn twice(x: f32) -> f32 { return add_f(x, x); }
fn add_f(a: f32, b: f32) -> f32 { return a + b; }
fn noret() { return; }
fn caller() -> i32 { noret(); return add(1, 2); }

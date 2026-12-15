struct P { a: i32, b: f32 }
fn mk() -> P { return P(1, 2.0); }
fn consume() -> f32 { let p = mk(); return p.b + f32(p.a); }

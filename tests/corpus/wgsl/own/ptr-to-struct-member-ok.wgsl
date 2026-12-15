struct S { a: array<i32, 4> }
fn f(p: ptr<function, array<i32, 4>>) { (*p)[1] = 3; }
fn g() { var s: S; f(&s.a); }

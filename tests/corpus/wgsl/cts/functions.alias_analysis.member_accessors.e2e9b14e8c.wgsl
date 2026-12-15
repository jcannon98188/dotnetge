
struct S { a : i32 }

var<private> x : S;
var<private> y : S;

fn callee(pa : ptr<private, S>, pb : ptr<private, S>) -> i32 {
  { let p = &*&(*pa).a; }
  { let p = &*&(*pb).a; }
  return 0;
}

fn caller() {
  callee(&x, &x);
}

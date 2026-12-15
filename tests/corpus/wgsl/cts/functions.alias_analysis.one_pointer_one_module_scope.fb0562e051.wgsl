
var<private> x : i32;
var<private> y : i32;

fn callee(pb : ptr<private, i32>) -> i32 {
  { var arr : array<i32, 4>; _ = arr[x]; }
  { let p = &*&*pb; }
  return 0;
}

fn caller() {
  callee(&y);
}

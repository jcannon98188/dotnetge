
var<private> x : i32;
var<private> y : i32;

fn callee(pb : ptr<private, i32>) -> i32 {
  x = 42;
  { var arr : array<i32, 4>; _ = arr[*pb]; }
  return 0;
}

fn caller() {
  callee(&x);
}

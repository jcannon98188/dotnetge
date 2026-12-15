
var<private> x : i32;
var<private> y : i32;

fn callee(pb : ptr<private, i32>) -> i32 {
  { let tmp = x; }
  { return *pb; }
  return 0;
}

fn caller() {
  callee(&y);
}

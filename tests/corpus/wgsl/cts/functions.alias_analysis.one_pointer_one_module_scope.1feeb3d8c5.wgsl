
var<private> x : i32;
var<private> y : i32;

fn callee(pb : ptr<private, i32>) -> i32 {
  { var tmp : i32; tmp += x; }
  _ = f32(*pb);
  return 0;
}

fn caller() {
  callee(&y);
}

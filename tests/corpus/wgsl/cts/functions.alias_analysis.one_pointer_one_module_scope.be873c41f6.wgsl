
var<private> x : i32;
var<private> y : i32;

fn callee(pb : ptr<private, i32>) -> i32 {
  { let p = &*&x; }
  _ = bitcast<f32>(*pb);
  return 0;
}

fn caller() {
  callee(&x);
}

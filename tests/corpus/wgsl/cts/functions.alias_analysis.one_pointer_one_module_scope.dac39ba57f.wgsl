
var<private> x : i32;
var<private> y : i32;

fn callee(pb : ptr<private, i32>) -> i32 {
  _ = bitcast<f32>(x);
  switch(*pb) { default { break; } }
  return 0;
}

fn caller() {
  callee(&x);
}

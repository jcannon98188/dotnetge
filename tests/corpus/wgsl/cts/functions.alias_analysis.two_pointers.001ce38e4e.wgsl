



fn callee(pa : ptr<function, i32>,
          pb : ptr<function, i32>) -> i32 {
  { return *pa; }
  _ = bitcast<f32>(*pb);
  return 0;
}

fn caller() {
  var x : i32;
  var y : i32;
  callee(&x, &x);
}


var<private> x : i32;
var<private> y : i32;

fn callee(pa : ptr<private, i32>,
          pb : ptr<private, i32>) -> i32 {
  _ = *pa + 1;
  _ = bitcast<f32>(*pb);
  return 0;
}

fn caller() {
  
  
  callee(&x, &x);
}

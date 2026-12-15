
var<private> x : i32;
var<private> y : i32;

fn callee(pa : ptr<private, i32>,
          pb : ptr<private, i32>) -> i32 {
  _ = f32(*pa);
  _ = f32(*pb);
  return 0;
}

fn caller() {
  
  
  callee(&x, &x);
}

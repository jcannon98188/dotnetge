
var<private> x : i32;
var<private> y : i32;

fn callee(pa : ptr<private, i32>,
          pb : ptr<private, i32>) -> i32 {
  *pa = 42;
  _ = 1 + *pb;
  return 0;
}

fn caller() {
  
  
  callee(&x, &y);
}

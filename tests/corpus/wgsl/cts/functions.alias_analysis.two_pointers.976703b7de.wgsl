
var<private> x : i32;
var<private> y : i32;

fn callee(pa : ptr<private, i32>,
          pb : ptr<private, i32>) -> i32 {
  *pa = 42;
  { var tmp = *pb; }
  return 0;
}

fn caller() {
  
  
  callee(&x, &y);
}

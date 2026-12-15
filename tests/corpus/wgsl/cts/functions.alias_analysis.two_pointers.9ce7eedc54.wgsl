
var<private> x : i32;
var<private> y : i32;

fn callee(pa : ptr<private, i32>,
          pb : ptr<private, i32>) -> i32 {
  { var arr : array<i32, 4>; _ = arr[*pa]; }
  { var tmp = *pb; }
  return 0;
}

fn caller() {
  
  
  callee(&x, &x);
}

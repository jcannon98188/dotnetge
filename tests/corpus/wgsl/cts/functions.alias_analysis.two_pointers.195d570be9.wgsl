



fn callee(pa : ptr<function, i32>,
          pb : ptr<function, i32>) -> i32 {
  *pa = 42;
  { var arr : array<i32, 4>; _ = arr[*pb]; }
  return 0;
}

fn caller() {
  var x : i32;
  var y : i32;
  callee(&x, &x);
}


requires unrestricted_aliasing;




fn callee(pa : ptr<function, i32>,
          pb : ptr<function, i32>) -> i32 {
  *pa = 1;
  *pb = 2;
  return *pa;
}

fn caller() {
  var x : i32;
  var y : i32;
  callee(&x, &x);
}

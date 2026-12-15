
var<private> x : i32;
var<private> y : i32;

fn callee(pa : ptr<private, i32>,
          pb : ptr<private, i32>) -> i32 {
  switch(*pa) { default { break; } }
  _ = *pb + 1;
  return 0;
}

fn caller() {
  
  
  callee(&x, &x);
}

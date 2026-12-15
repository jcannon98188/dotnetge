
var<private> x : i32;
var<private> y : i32;

fn callee(pb : ptr<private, i32>) -> i32 {
  switch(x) { default { break; } }
  *pb = 42;
  return 0;
}

fn caller() {
  callee(&x);
}

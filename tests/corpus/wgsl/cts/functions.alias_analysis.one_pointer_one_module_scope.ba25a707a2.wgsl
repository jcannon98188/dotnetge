
var<private> x : i32;
var<private> y : i32;

fn callee(pb : ptr<private, i32>) -> i32 {
  switch(x) { default { break; } }
  _ = 1 + *pb;
  return 0;
}

fn caller() {
  callee(&x);
}

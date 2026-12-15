
var<private> x : vec4i;
var<private> y : vec4i;

fn callee(pa : ptr<private, vec4i>, pb : ptr<private, vec4i>) -> i32 {
  { let p = &*&(*pa); }
  let value = (*pb).wzyx;
  return 0;
}

fn caller() {
  callee(&x, &y);
}

fn inc(p: ptr<function, i32>) { *p = *p + 1; }
fn setx(p: ptr<function, vec3f>) { (*p).x = 1.0; p.y = 2.0; }
var<private> g: i32;
fn incg(p: ptr<private, i32>) { *p += 1; }

fn main() {
  var a = 0;
  inc(&a);
  var v = vec3f();
  setx(&v);
  incg(&g);
  let pa = &a;
  *pa = 5;
}

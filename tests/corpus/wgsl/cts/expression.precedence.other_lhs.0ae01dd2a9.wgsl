
    struct S {
      a : array<i32, 4>,
      b : i32,
    }
    fn main() {
      var v : S;
      let p = &v;
      let q = &v.a;

      (*p).a[2] = 1i;
    }
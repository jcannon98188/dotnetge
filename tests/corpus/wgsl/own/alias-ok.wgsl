alias Vec = vec3f;
alias Arr = array<Vec, 4>;
alias Id = u32;

fn f(a: Arr, i: Id) -> Vec { return a[i] + Vec(1.0); }

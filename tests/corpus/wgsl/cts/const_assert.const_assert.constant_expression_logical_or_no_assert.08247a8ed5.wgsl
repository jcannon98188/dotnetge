
const one = 1;
const two = 2;
const three = 3;
const is_true = true;
const is_false = false;
fn f() { const_assert (!((!is_true) || (any(vec3(false, false, false))))); }
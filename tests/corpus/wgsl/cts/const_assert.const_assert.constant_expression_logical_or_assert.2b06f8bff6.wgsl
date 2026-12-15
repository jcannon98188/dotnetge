
const one = 1;
const two = 2;
const three = 3;
const is_true = true;
const is_false = false;
fn f() { const_assert (!((any(vec3(false, false, false))) || (min(three, max(two, one)) == 2))); }
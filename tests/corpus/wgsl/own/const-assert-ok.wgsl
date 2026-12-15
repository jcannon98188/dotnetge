const a = 2;
const_assert a > 1;
const_assert sizeof_ok;
const sizeof_ok = true;
fn f() { const_assert a == 2; }

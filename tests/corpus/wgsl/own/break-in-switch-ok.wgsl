fn f(x: i32) -> i32 {
  var r = 0;
  switch x {
    case 1 { r = 1; break; }
    default { r = 2; }
  }
  return r;
}

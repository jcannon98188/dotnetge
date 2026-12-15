fn f(x: i32) -> i32 {
  switch x {
    case 0: { return 1; }
    case 1, 2: { return 2; }
    case 3, default: { return 3; }
  }
}

fn g(x: u32) -> u32 {
  var r = 0u;
  switch x {
    case 1u { r = 5u; }
    default { r = 7u; }
  }
  return r;
}

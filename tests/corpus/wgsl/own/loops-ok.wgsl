fn f() -> i32 {
  var s = 0;
  for (var i = 0; i < 10; i++) {
    if (i == 3) { continue; }
    if (i == 8) { break; }
    s += i;
  }
  var j = 0;
  while (j < 5) { j++; }
  loop {
    s += 1;
    if (s > 100) { break; }
    continuing {
      s += 2;
      break if s > 50;
    }
  }
  for (;;) { break; }
  return s + j;
}

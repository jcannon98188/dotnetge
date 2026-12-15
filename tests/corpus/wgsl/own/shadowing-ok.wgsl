const x = 1;
fn f(x: i32) -> i32 {
  let y = x;
  {
    let y = y + 1;
    var x = y;
    x += 1;
    return x;
  }
}

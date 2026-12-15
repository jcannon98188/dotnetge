override width: u32 = 4;
override scale: f32;
@id(7) override flag: bool = true;
@id(3) override height: i32 = 2;

@compute @workgroup_size(width)
fn main() {
  let x = f32(width) * scale;
  if (flag) { _ = x + f32(height); }
}

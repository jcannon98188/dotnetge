
struct S {
  @id(1) override a: i32,
}

@workgroup_size(1, 1, 1)
@compute fn main() {}
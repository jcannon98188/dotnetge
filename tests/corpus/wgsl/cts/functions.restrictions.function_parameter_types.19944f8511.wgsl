





struct runtime_array_struct {
  arr : array<u32>
}

struct constructible {
  a : i32,
  b : u32,
  c : f32,
  d : bool,
}

struct host_shareable {
  a : i32,
  b : u32,
  c : f32,
}

struct struct_with_array {
  a : array<constructible, 4>
}

override override_no_default : u32;
override override_default = 4u;
override override_expr = override_default + 2;



fn foo(param : ptr<storage, buffer<128>, read_write>) {
}
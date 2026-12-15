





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


@group(0) @binding(0)
var t : texture_2d<f32>;
@group(0) @binding(1)
var s : sampler;
@group(0) @binding(2)
var s_depth : sampler_comparison;
@group(0) @binding(3)
var t_storage : texture_storage_2d<rgba8unorm, write>;
@group(0) @binding(4)
var t_depth : texture_depth_2d;
@group(0) @binding(5)
var t_multisampled : texture_multisampled_2d<f32>;
@group(0) @binding(6)
var t_external : texture_external;

@group(1) @binding(0)
var<storage> ro_host_shareable : host_shareable;
@group(1) @binding(1)
var<storage, read_write> rw_host_shareable : host_shareable;
@group(1) @binding(2)
var<uniform> uniform_host_shareable : host_shareable;



@group(2) @binding(0) var<storage, read_write> storage_buffer_unsized : buffer;
@group(2) @binding(1) var<storage, read_write> storage_buffer_sized : buffer<128>;
@group(2) @binding(2) var<storage, read_write> storage_buffer_sized_small : buffer<64>;
@group(2) @binding(3) var<storage> ro_storage_buffer_unsized : buffer;
@group(2) @binding(4) var<storage> ro_storage_buffer_sized : buffer<128>;
@group(2) @binding(5) var<storage> ro_storage_buffer_sized_small : buffer<64>;
@group(2) @binding(6) var<uniform> uniform_buffer_sized : buffer<128>;
@group(2) @binding(7) var<uniform> uniform_buffer_sized_small : buffer<64>;

var<workgroup> wg_buffer_sized : buffer<128>;
var<workgroup> wg_buffer_sized_small : buffer<64>;
var<workgroup> wg_buffer_override_no_default : buffer<override_no_default>;
var<workgroup> wg_buffer_override_default : buffer<override_default>;
var<workgroup> wg_buffer_override_expr : buffer<override_expr>;


fn bar(param : ptr<storage, buffer<128>>) { }

var<private> g_u32 : u32;
var<private> g_i32 : i32;
var<private> g_f32 : f32;
var<private> g_bool : bool;
var<private> g_vec2 : vec2u;
var<private> g_vec3 : vec3i;
var<private> g_vec4 : vec4f;
var<private> g_mat2x2 : mat2x2f;
var<private> g_mat2x3 : mat2x3f;
var<private> g_mat2x4 : mat2x4f;
var<private> g_mat3x2 : mat3x2f;
var<private> g_mat3x3 : mat3x3f;
var<private> g_mat3x4 : mat3x4f;
var<private> g_mat4x2 : mat4x2f;
var<private> g_mat4x3 : mat4x3f;
var<private> g_mat4x4 : mat4x4f;
var<private> g_array1 : array<u32, 4>;
var<private> g_array2 : array<vec2f, 2>;
var<private> g_array3 : array<constructible, 4>;
var<private> g_array4 : array<mat2x2f, 4>;
var<private> g_array5 : array<bool, 4>;
var<private> g_constructible : constructible;
var<private> g_struct_with_array : struct_with_array;

var<workgroup> wg_override_no_default : array<u32, override_no_default>;
var<workgroup> wg_override_default : array<f32, override_default>;
var<workgroup> wg_override_expr : array<vec4f, override_expr>;

fn foo() {
  var f_u32 : u32;
  var f_i32 : i32;
  var f_f32 : f32;
  var f_bool : bool;
  var f_vec2 : vec2u;
  var f_vec3 : vec3i;
  var f_vec4 : vec4f;
  var f_mat2x2 : mat2x2f;
  var f_mat2x3 : mat2x3f;
  var f_mat2x4 : mat2x4f;
  var f_mat3x2 : mat3x2f;
  var f_mat3x3 : mat3x3f;
  var f_mat3x4 : mat3x4f;
  var f_mat4x2 : mat4x2f;
  var f_mat4x3 : mat4x3f;
  var f_mat4x4 : mat4x4f;
  var f_array1 : array<u32, 4>;
  var f_array2 : array<vec2f, 2>;
  var f_array3 : array<constructible, 4>;
  var f_array4 : array<mat2x2f, 4>;
  var f_array5 : array<bool, 4>;
  var f_constructible : constructible;
  var f_struct_with_array : struct_with_array;
  let ptr_f_u32 = &f_u32;
  let ptr_f_constructible = &f_constructible;
  let ptr_g_u32 = &g_u32;
  let ptr_g_constructible = &g_constructible;
  let let_let_f_u32 = ptr_f_u32;

  bar(&wg_buffer_override_expr);
}


    struct T {
      a : f32
    }
    struct S {
m0 : i32,
m1 : u32,
m2 : f32,
m3 : bool,
m4 : array<u32, 4>,
m5 : array<T, 2>,
m6 : vec2f,
m7 : vec3u,
m8 : vec4i,
m9 : mat2x2f,
m10 : T,
}
    fn foo() {
      var x : i32;
      var v : S = S();
let tmp0 : i32 = v.m0;
let tmp1 : u32 = v.m1;
let tmp2 : f32 = v.m2;
let tmp3 : bool = v.m3;
let tmp4 : array<u32, 4> = v.m4;
let tmp5 : array<T, 2> = v.m5;
let tmp6 : vec2f = v.m6;
let tmp7 : vec3u = v.m7;
let tmp8 : vec4i = v.m8;
let tmp9 : mat2x2f = v.m9;
let tmp10 : T = v.m10;
}
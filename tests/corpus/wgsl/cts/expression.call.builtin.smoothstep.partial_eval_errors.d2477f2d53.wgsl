

override o_low : f32;
override o_high : f32;
fn foo() {
  var x : vec3<f32>;
  var v_low : vec3<f32>;
  var v_high : vec3<f32>;
  let tmp = smoothstep(vec3(10.0f, 10.0f, 10.0f), vec3<f32>(o_high), x);
}
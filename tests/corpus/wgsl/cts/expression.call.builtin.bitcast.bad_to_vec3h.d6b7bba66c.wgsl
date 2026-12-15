
enable f16;
@fragment
fn main() {
  var src : vec3<f16>;
  let dst = bitcast<vec4u>(src);
}
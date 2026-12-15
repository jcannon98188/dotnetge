
enable f16;
@fragment
fn main() {
  var src : vec4u;
  let dst = bitcast<f16>(src);
}
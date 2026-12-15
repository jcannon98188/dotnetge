
enable f16;

var<private> f16 : f16;

fn sibling() {
  
}

@vertex
fn vtx() -> @builtin(position) vec4f {
  
  _ = f16(2);
  return vec4f(1);
}
    
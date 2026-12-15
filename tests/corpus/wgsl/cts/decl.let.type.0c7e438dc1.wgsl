

@group(0) @binding(0) var tex1d : texture_storage_1d<rgba32float, write>;
fn foo() {
  let x : texture_storage_1d<rgba32float, write> = tex1d;
}
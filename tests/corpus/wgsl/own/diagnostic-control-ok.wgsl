diagnostic(off, derivative_uniformity);
@diagnostic(warning, derivative_uniformity)
fn f() {}
fn g() {
  @diagnostic(off, derivative_uniformity) if true { }
}

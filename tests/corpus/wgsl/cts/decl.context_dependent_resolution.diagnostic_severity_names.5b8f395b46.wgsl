
    
  diagnostic(off, derivative_uniformity);
  @diagnostic(off, derivative_uniformity) fn foo() { }
  
    override off : u32 = 0;
    fn use_var() -> u32 {
      return off;
    }
    

    
  diagnostic(off, unknown.rule);
  @diagnostic(warning, unknown.rule) fn foo() { }
    const unknown : u32 = 0;
    fn use_var() -> u32 {
      return unknown;
    }
    

    alias alias_u32 = u32;
    alias alias_alias_u32 = alias_u32;
    
    struct S { x : alias_u32 }
    const c_u32 = 0u;
    const c = S(c_u32);
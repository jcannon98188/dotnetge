
      

      alias VarType = i32;
      alias PtrType = ptr<private, VarType >;

      var<private> a : VarType;

      fn foo() {
        
        let p : PtrType = &a;
        var deref : VarType = (*(&a));
      }
    
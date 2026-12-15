
          
          struct S { @align(16) member : bool }
          alias VarType = array<S, 10>;
          alias PtrType = ptr<function, VarType >;
          

          fn foo() {
            var<function> a : VarType;
            let p : PtrType = &a;
            var deref : bool = (*(&a))[0].member;
          }
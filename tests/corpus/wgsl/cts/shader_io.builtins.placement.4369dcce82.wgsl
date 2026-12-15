
      
      var<private> priv_var : u32;

      
      @group(0) @binding(0)
      var<storage> stor_var : u32;

      struct A {
        
        a : u32,
      }

      fn v(@builtin(vertex_index) i : u32) ->
             u32 { return 1; }

      @vertex
      
      fn f(
        @location(0) b : u32,
      ) -> @builtin(position) vec4f {
        
        var<function> func_v : u32;

        
        while false {}

        return vec4(1, 1, 1, 1);
      }
    
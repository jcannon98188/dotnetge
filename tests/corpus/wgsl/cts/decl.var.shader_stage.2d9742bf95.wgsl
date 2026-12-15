
    @group(0) @binding(0) var v : sampler;
    @vertex
        fn main() -> @builtin(position) vec4f {
          
          _ = v;
          return vec4f();
        }
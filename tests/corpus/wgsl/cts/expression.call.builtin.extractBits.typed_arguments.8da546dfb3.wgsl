alias u32_alias = u32;

      @group(0) @binding(0) var s: sampler;
      @group(0) @binding(1) var t: texture_2d<f32>;

      var<workgroup> a: atomic<u32>;

      struct A {
        i: u32,
      }
      struct B {
        arry: array<u32>,
      }
      @group(0) @binding(3) var<storage> k: B;


      @vertex
      fn main() -> @builtin(position) vec4<f32> {
        
        
        
        _ = extractBits(0u,vec2<bool>(false,true),vec3(0.0f, 0.0f, 0.0f));
        return vec4<f32>(.4, .2, .3, .1);
      }
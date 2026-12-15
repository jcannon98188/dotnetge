

      @vertex
      fn main() -> @builtin(position) vec4f {
        foo();
        return vec4f();
      }
    
@group(0) @binding(0) var s: sampler;
@group(0) @binding(1) var t: texture_2d_array<f32>;

fn foo() {
  _ = textureSampleBias(t, s, vec2(0.0f, 0.0f), 0, 0);
}

    @group(0) @binding(0) var t : texture_2d<f32>;
    @group(0) @binding(1) var s : sampler;
    fn foo() {
      _ = textureSampleBaseClampToEdge(t,s, vec2(0,0));
    }
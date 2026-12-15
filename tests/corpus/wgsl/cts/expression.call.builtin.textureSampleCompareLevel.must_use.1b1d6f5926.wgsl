
    @group(0) @binding(0) var t : texture_depth_2d;
    @group(0) @binding(1) var s : sampler_comparison;
    fn foo() {
      _ = textureSampleCompareLevel(t, s, vec2(0,0), 0);
    }
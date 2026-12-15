
    @group(0) @binding(0) var t : texture_2d<f32>;
    fn foo() {
      _ = textureLoad(t, vec2(0,0), 0);
    }

    @group(0) @binding(0) var t : texture_2d_array<f32>;
    fn foo() {
       textureNumLayers(t);
    }
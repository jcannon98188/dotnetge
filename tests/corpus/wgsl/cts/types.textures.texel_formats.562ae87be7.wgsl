
    @group(0) @binding(0) var tex: texture_storage_2d<r16float, read>;
    @compute @workgroup_size(1) fn main() {
        let v : vec4<u32> = textureLoad(tex, vec2u(0));
        _ = v;
    }

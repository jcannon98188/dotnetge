@group(0) @binding(0) var s: sampler;
@group(0) @binding(1) var c: sampler_comparison;
@group(0) @binding(2) var t: texture_2d<f32>;
@group(0) @binding(3) var ti: texture_2d<i32>;
@group(0) @binding(4) var tu: texture_cube_array<u32>;
@group(0) @binding(5) var tm: texture_multisampled_2d<f32>;
@group(0) @binding(6) var td: texture_depth_2d_array;
@group(0) @binding(7) var tdc: texture_depth_cube;
@group(0) @binding(8) var t1: texture_1d<f32>;
@group(0) @binding(9) var tsa: texture_storage_2d_array<rgba32float, read_write>;
@group(0) @binding(10) var ts1: texture_storage_1d<r32uint, write>;
@group(0) @binding(11) var ts3: texture_storage_3d<rgba16float, write>;
fn f() { _ = s; _ = c; _ = t; _ = ti; _ = tu; _ = tm; _ = td; _ = tdc; _ = t1; _ = tsa; _ = ts1; _ = ts3; }

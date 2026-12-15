
@group(0) @binding(0) var t: texture_storage_1d<rgba8unorm,write>;
@fragment fn fs() -> @location(0) vec4f {
  textureStore(t, vec4(1.0f, 1.0f, 1.0f, 1.0f), vec4f(0));
  return vec4f(0);
}

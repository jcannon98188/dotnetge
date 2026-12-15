
@group(0) @binding(0) var t: texture_storage_2d<rg16float, write>;
@fragment fn fs() -> @location(0) vec4f {
  let v: vec4<i32> = textureDimensions(t);
  return vec4f(0);
}
